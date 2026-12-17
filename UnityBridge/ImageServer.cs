using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace UnityBridge
{
    // 一帧图像：40 字节头 + Mono8 灰度像素（自上而下逐行，无压缩）
    public sealed class GrayImageFrame
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public ushort Version { get; init; }
        public ushort MessageType { get; init; }
        public ushort Format { get; init; }
        public long CaptureTicks { get; init; }
        public float BeltSpeed { get; init; }
        public uint RequestId { get; init; }
        public byte[] Pixels { get; init; } = Array.Empty<byte>();
    }

    public sealed class CaptureRequestResult
    {
        public bool Success => Frame != null;
        public GrayImageFrame? Frame { get; init; }
        public uint RequestId { get; init; }
        public bool AckReceived { get; init; }
        public string Error { get; init; } = "";
    }

    public sealed class StartCalibrationResult
    {
        public bool Success { get; init; }
        public uint RequestId { get; init; }
        public bool Reused { get; init; }
        public bool AckReceived { get; init; }
        public string Error { get; init; } = "";
    }

    public sealed class CalibrationActionResult
    {
        public bool Success { get; init; }
        public uint RequestId { get; init; }
        public bool AckReceived { get; init; }
        public string Error { get; init; } = "";
    }

    public sealed class ProductionActionResult
    {
        public bool Success { get; init; }
        public uint RequestId { get; init; }
        public bool AckReceived { get; init; }
        public string Error { get; init; } = "";
    }

    // TCP 9001 服务端，双向协议 v2：
    // 上位机 → Unity 请求（16 字节，小端）：
    //   0 magic "CREQ" | 4 uint16 version(2) | 6 uint16 type(1=请求拍照, 2=开始标定, 3=释放标定工件, 4=吸起标定工件,
    //       5=生产吸取普通工件, 6=生产释放普通工件, 7=标记下一件 NG)
    //   8 uint32 requestId | 12 uint32 flags（旧请求为 0；type=5 的 bit0 强制真空吸取失败）
    //   type=1 只抓拍不生成工件；type=2 在吸嘴挂载点生成标定工件不抓拍；
    //   type=3 释放标定工件到传送带；type=4 把已放置的标定工件重新挂回吸嘴；
    //   type=5 吸取普通传送带工件并检查真空；type=6 释放吸嘴上的普通工件；type=7 标记下一件 NG
    // Unity → 上位机 图像帧（40 字节头 + Mono8 payload）：
    //   0 magic "GIMG" | 4 uint16 version(2) | 6 uint16 type(1=飞拍上传, 2=拍照响应) | 8 uint16 format(1=Mono8)
    //   10 uint16 保留 | 12 uint32 width | 16 uint32 height | 20 int64 抓拍时刻 UTC ticks
    //   28 float32 皮带速度 mm/s | 32 uint32 requestId（飞拍为 0） | 36 uint32 payloadLength（=width*height）
    // Unity → 上位机 应答帧（16 字节，与图像帧共用连接，靠 magic 区分）：
    //   0 magic "CREP" | 4 uint16 version(2) | 6 uint16 stage(1=请求收到,2=工件生成结果,3=拍照完成,4=图像发送结果,5=放置结果,6=吸起结果,
    //       7=生产吸取结果,8=生产释放结果,9=下一件 NG 标记结果)
    //   8 uint32 requestId | 12 uint16 result(0=成功,1=失败) | 14 uint16 detail
    //   stage=2 detail: 成功 1=新建工件, 2=复用已有工件；失败 1=配置错误, 2=实例化失败, 3=未挂到吸嘴, 4=重复 RequestId 且工件已放置
    //   stage=4 detail: 1=已发送, 2=入队失败, 3=发送异常
    //   stage=5/6 detail: 成功 1=已完成；失败 1=无标定工件, 2=状态不符, 3=内部错误, 4=重复 RequestId
    //   stage=7 detail: 成功 1=已吸起；失败 1=附近无工件, 2=状态不符, 3=配置错误, 4=真空吸取检查失败, 5=超出抓取容差
    //   stage=8 detail: 成功 1=已释放；失败 1=吸嘴上无工件, 2=状态不符, 3=配置/内部错误
    //   stage=9 detail: 成功 1=已标记；失败 1=配置错误
    public sealed class ImageServer
    {
        private const int HeaderSize = 40;
        private const int RequestHeaderSize = 16;
        private const int AckSize = 16;
        private const ushort ProtocolVersion = 2;
        private const ushort MessageTypeFlyShot = 1;
        private const ushort MessageTypeCaptureResponse = 2;
        private const ushort MessageTypeCaptureRequest = 1;
        private const ushort MessageTypeStartCalibration = 2;
        private const ushort MessageTypeReleaseCalibration = 3;
        private const ushort MessageTypePickCalibration = 4;
        private const ushort MessageTypePickProduction = 5;
        private const ushort MessageTypeReleaseProduction = 6;
        private const ushort MessageTypeMarkNextNg = 7;
        private const uint RequestFlagForceVacuumFailure = 1u;
        private const ushort AckStageRequestReceived = 1;
        private const ushort AckStageWorkpiece = 2;
        private const ushort AckStageCapture = 3;
        private const ushort AckStageImage = 4;
        private const ushort AckStageRelease = 5;
        private const ushort AckStagePick = 6;
        private const ushort AckStageProductionPick = 7;
        private const ushort AckStageProductionRelease = 8;
        private const ushort AckStageMarkNg = 9;
        private const ushort Mono8Format = 1;

        // 头里的长度是对方给的，分配前先挡住离谱的值，免得一个坏头就把内存吃光
        private const int MaxPayloadBytes = 64 * 1024 * 1024;

        private readonly int _port;
        private readonly object _gate = new();
        private readonly Dictionary<uint, TaskCompletionSource<CaptureRequestResult>> _pending = new();
        private readonly Dictionary<uint, TaskCompletionSource<StartCalibrationResult>> _pendingCalibration = new();
        private readonly Dictionary<uint, PendingCalibrationAction> _pendingCalibrationActions = new();
        private readonly Dictionary<uint, PendingProductionAction> _pendingProductionActions = new();
        private readonly SemaphoreSlim _writeGate = new(1, 1);

        private sealed class PendingCalibrationAction
        {
            public ushort ExpectedStage { get; init; }
            public string ActionLabel { get; init; } = "";
            public TaskCompletionSource<CalibrationActionResult> Completion { get; init; } = null!;
        }

        private sealed class PendingProductionAction
        {
            public ushort ExpectedStage { get; init; }
            public string ActionLabel { get; init; } = "";
            public TaskCompletionSource<ProductionActionResult> Completion { get; init; } = null!;
        }

        private NetworkStream? _stream;
        private TcpClient? _client;
        private int _nextRequestId;

        // 事件在后台线程触发，界面那边要自己切回 UI 线程
        public event Action<string>? Message;
        public event Action<GrayImageFrame>? FrameReceived;

        public ImageServer(int port)
        {
            _port = port;
        }

        public bool IsConnected
        {
            get { lock (_gate) return _stream != null; }
        }

        public async Task RunAsync(CancellationToken token)
        {
            var listener = new TcpListener(IPAddress.Loopback, _port);
            listener.Start();
            Report($"监听 127.0.0.1:{_port}，等待 Unity 连接…");

            while (!token.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    lock (_gate)
                    {
                        _client = client;
                        _stream = stream;
                    }

                    Report($"Unity 已连接：{client.Client.RemoteEndPoint}");
                    try
                    {
                        await ReceiveAsync(stream, token);
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            if (ReferenceEquals(_stream, stream))
                            {
                                _stream = null;
                                _client = null;
                            }
                        }
                        FailPending("Unity 已断开");
                        Report("Unity 已断开，继续监听");
                    }
                }
            }

            listener.Stop();
        }

        // 发一次单帧拍照请求（type=1，只抓拍）并等带同一个 RequestId 的响应帧；超时、取消、断线都以失败结果返回
        public async Task<CaptureRequestResult> RequestCaptureAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            uint requestId;
            TaskCompletionSource<CaptureRequestResult> pending;
            lock (_gate)
            {
                if (_stream == null)
                {
                    return new CaptureRequestResult
                    {
                        Error = "Unity 图像链路未连接（请先在实时监控页开启 Unity 仿真，并确认 Unity 图像端已连接）"
                    };
                }

                requestId = (uint)Interlocked.Increment(ref _nextRequestId);
                pending = new TaskCompletionSource<CaptureRequestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pending[requestId] = pending;
            }

            string? sendError = await SendRequestAsync(MessageTypeCaptureRequest, requestId, cancellationToken);
            if (sendError != null)
            {
                RemovePending(requestId);
                return new CaptureRequestResult { RequestId = requestId, Error = sendError };
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                return await pending.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                if (pending.Task.IsCompletedSuccessfully) return pending.Task.Result;

                RemovePending(requestId);
                string error = cancellationToken.IsCancellationRequested
                    ? $"已取消请求（RequestId={requestId}）"
                    : $"等待 Unity 响应超时（{timeout.TotalSeconds:0.#} 秒，RequestId={requestId}）";
                return new CaptureRequestResult { RequestId = requestId, Error = error };
            }
        }

        // 发一次开始标定请求（type=2，只在吸嘴挂载点生成/挂载标定工件不抓拍），等 Unity 工件生成结果（CREP stage=2）
        public async Task<StartCalibrationResult> StartCalibrationAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            uint requestId;
            TaskCompletionSource<StartCalibrationResult> pending;
            lock (_gate)
            {
                if (_stream == null)
                {
                    return new StartCalibrationResult
                    {
                        Error = "Unity 图像链路未连接（请先在实时监控页开启 Unity 仿真，并确认 Unity 图像端已连接）"
                    };
                }

                requestId = (uint)Interlocked.Increment(ref _nextRequestId);
                pending = new TaskCompletionSource<StartCalibrationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingCalibration[requestId] = pending;
            }

            string? sendError = await SendRequestAsync(MessageTypeStartCalibration, requestId, cancellationToken);
            if (sendError != null)
            {
                RemoveCalibrationPending(requestId);
                return new StartCalibrationResult { RequestId = requestId, Error = sendError };
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                return await pending.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                if (pending.Task.IsCompletedSuccessfully) return pending.Task.Result;

                RemoveCalibrationPending(requestId);
                string error = cancellationToken.IsCancellationRequested
                    ? $"已取消开始标定（RequestId={requestId}）"
                    : $"等待 Unity 生成标定工件超时（{timeout.TotalSeconds:0.#} 秒，RequestId={requestId}）";
                return new StartCalibrationResult { RequestId = requestId, Error = error };
            }
        }

        // 发一次释放标定工件请求（type=3），等 Unity 的放件结果（CREP stage=5）
        public Task<CalibrationActionResult> ReleaseCalibrationWorkpieceAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return RunCalibrationActionAsync(
                MessageTypeReleaseCalibration, AckStageRelease, "释放标定工件",
                "等待 Unity 释放标定工件超时", timeout, cancellationToken);
        }

        // 发一次吸起标定工件请求（type=4），等 Unity 的吸起结果（CREP stage=6）
        public Task<CalibrationActionResult> PickCalibrationWorkpieceAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return RunCalibrationActionAsync(
                MessageTypePickCalibration, AckStagePick, "吸起标定工件",
                "等待 Unity 吸起标定工件超时", timeout, cancellationToken);
        }

        // 发一次生产吸取请求（type=5，flags bit0 可强制模拟真空失败），等 Unity 的吸取结果（CREP stage=7）
        public Task<ProductionActionResult> PickProductionWorkpieceAsync(
            TimeSpan timeout, bool forceVacuumFailure, CancellationToken cancellationToken)
        {
            return RunProductionActionAsync(
                MessageTypePickProduction,
                forceVacuumFailure ? RequestFlagForceVacuumFailure : 0u,
                AckStageProductionPick, "生产吸取工件", "等待 Unity 生产吸取工件超时",
                timeout, cancellationToken);
        }

        // 发一次生产释放请求（type=6），等 Unity 的释放结果（CREP stage=8）
        public Task<ProductionActionResult> ReleaseProductionWorkpieceAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return RunProductionActionAsync(
                MessageTypeReleaseProduction, 0u, AckStageProductionRelease,
                "生产释放工件", "等待 Unity 生产释放工件超时", timeout, cancellationToken);
        }

        // 发一次标记下一件 NG 请求（type=7），等 Unity 标记结果（CREP stage=9）
        public Task<ProductionActionResult> SetNextProductionNgAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            return RunProductionActionAsync(
                MessageTypeMarkNextNg, 0u, AckStageMarkNg,
                "标记下一件 NG", "等待 Unity 标记下一件 NG 超时", timeout, cancellationToken);
        }

        private async Task<ProductionActionResult> RunProductionActionAsync(
            ushort messageType, uint flags, ushort expectedStage, string actionLabel, string timeoutPrefix,
            TimeSpan timeout, CancellationToken cancellationToken)
        {
            uint requestId;
            TaskCompletionSource<ProductionActionResult> pending;
            lock (_gate)
            {
                if (_stream == null)
                {
                    return new ProductionActionResult
                    {
                        Error = "Unity 图像链路未连接（请先在实时监控页开启 Unity 仿真，并确认 Unity 图像端已连接）"
                    };
                }

                requestId = (uint)Interlocked.Increment(ref _nextRequestId);
                pending = new TaskCompletionSource<ProductionActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingProductionActions[requestId] = new PendingProductionAction
                {
                    ExpectedStage = expectedStage,
                    ActionLabel = actionLabel,
                    Completion = pending
                };
            }

            string? sendError = await SendRequestAsync(messageType, requestId, cancellationToken, flags);
            if (sendError != null)
            {
                RemoveProductionAction(requestId);
                return new ProductionActionResult { RequestId = requestId, Error = sendError };
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                return await pending.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                if (pending.Task.IsCompletedSuccessfully) return pending.Task.Result;

                RemoveProductionAction(requestId);
                string error = cancellationToken.IsCancellationRequested
                    ? $"已取消{actionLabel}（RequestId={requestId}）"
                    : $"{timeoutPrefix}（{timeout.TotalSeconds:0.#} 秒，RequestId={requestId}）";
                return new ProductionActionResult { RequestId = requestId, Error = error };
            }
        }

        private async Task<CalibrationActionResult> RunCalibrationActionAsync(
            ushort messageType, ushort expectedStage, string actionLabel, string timeoutPrefix,
            TimeSpan timeout, CancellationToken cancellationToken)
        {
            uint requestId;
            TaskCompletionSource<CalibrationActionResult> pending;
            lock (_gate)
            {
                if (_stream == null)
                {
                    return new CalibrationActionResult
                    {
                        Error = "Unity 图像链路未连接（请先在实时监控页开启 Unity 仿真，并确认 Unity 图像端已连接）"
                    };
                }

                requestId = (uint)Interlocked.Increment(ref _nextRequestId);
                pending = new TaskCompletionSource<CalibrationActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingCalibrationActions[requestId] = new PendingCalibrationAction
                {
                    ExpectedStage = expectedStage,
                    ActionLabel = actionLabel,
                    Completion = pending
                };
            }

            string? sendError = await SendRequestAsync(messageType, requestId, cancellationToken);
            if (sendError != null)
            {
                RemoveCalibrationAction(requestId);
                return new CalibrationActionResult { RequestId = requestId, Error = sendError };
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                return await pending.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                if (pending.Task.IsCompletedSuccessfully) return pending.Task.Result;

                RemoveCalibrationAction(requestId);
                string error = cancellationToken.IsCancellationRequested
                    ? $"已取消{actionLabel}（RequestId={requestId}）"
                    : $"{timeoutPrefix}（{timeout.TotalSeconds:0.#} 秒，RequestId={requestId}）";
                return new CalibrationActionResult { RequestId = requestId, Error = error };
            }
        }

        private async Task<string?> SendRequestAsync(
            ushort messageType, uint requestId, CancellationToken cancellationToken, uint flags = 0)
        {
            try
            {
                await _writeGate.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return $"已取消请求（RequestId={requestId}）";
            }

            NetworkStream? stream = null;
            try
            {
                lock (_gate)
                {
                    if (_stream == null)
                        return $"Unity 已断开，请求未完成（RequestId={requestId}）";
                    stream = _stream;
                }

                byte[] request = BuildRequest(requestId, messageType, flags);
                await stream.WriteAsync(request, cancellationToken);
                return null;
            }
            catch (OperationCanceledException)
            {
                if (stream != null) CloseStream(stream);
                return $"已取消请求（RequestId={requestId}）";
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
            {
                if (stream != null) CloseStream(stream);
                return $"发送请求失败：{e.Message}（RequestId={requestId}）";
            }
            finally
            {
                _writeGate.Release();
            }
        }

        private async Task ReceiveAsync(NetworkStream stream, CancellationToken token)
        {
            bool isFirstFrame = true;
            var magic = new byte[4];
            var headerTail = new byte[HeaderSize - 4];
            var ackTail = new byte[AckSize - 4];

            while (true)
            {
                GrayImageFrame frame;
                try
                {
                    if (!await ReadExactlyAsync(stream, magic, token)) return;

                    bool isImageMagic = magic[0] == (byte)'G' && magic[1] == (byte)'I'
                        && magic[2] == (byte)'M' && magic[3] == (byte)'G';
                    bool isAckMagic = magic[0] == (byte)'C' && magic[1] == (byte)'R'
                        && magic[2] == (byte)'E' && magic[3] == (byte)'P';
                    if (!isImageMagic && !isAckMagic)
                    {
                        FailProtocol("帧头既不是 GIMG 也不是 CREP，无法继续对齐，断开等重连");
                        return;
                    }

                    if (isAckMagic)
                    {
                        if (!await ReadExactlyAsync(stream, ackTail, token)) return;
                        ushort ackVersion = ReadUInt16(ackTail, 0);
                        if (ackVersion != ProtocolVersion)
                        {
                            FailProtocol($"不支持的应答协议版本 version={ackVersion}（需要 {ProtocolVersion}），断开等重连");
                            return;
                        }

                        ushort stage = ReadUInt16(ackTail, 2);
                        uint ackRequestId = ReadUInt32(ackTail, 4);
                        ushort ackResult = ReadUInt16(ackTail, 8);
                        ushort ackDetail = ReadUInt16(ackTail, 10);
                        HandleAck(stage, ackRequestId, ackResult, ackDetail);
                        continue;
                    }

                    if (!await ReadExactlyAsync(stream, headerTail, token)) return;
                    var header = new byte[HeaderSize];
                    magic.CopyTo(header, 0);
                    headerTail.CopyTo(header, 4);

                    ushort version = ReadUInt16(header, 4);
                    ushort messageType = ReadUInt16(header, 6);
                    ushort format = ReadUInt16(header, 8);
                    if (version != ProtocolVersion)
                    {
                        FailProtocol($"不支持的协议版本 version={version}（需要 {ProtocolVersion}），断开等重连");
                        return;
                    }
                    if (format != Mono8Format)
                    {
                        FailProtocol($"不支持的图像格式 format={format}（只支持 Mono8），断开等重连");
                        return;
                    }
                    if (messageType != MessageTypeFlyShot && messageType != MessageTypeCaptureResponse)
                    {
                        FailProtocol($"不支持的消息类型 type={messageType}，断开等重连");
                        return;
                    }

                    int width = (int)ReadUInt32(header, 12);
                    int height = (int)ReadUInt32(header, 16);
                    long captureTicks = ReadInt64(header, 20);
                    float beltSpeed = BitConverter.Int32BitsToSingle(ReadInt32(header, 28));
                    uint requestId = ReadUInt32(header, 32);
                    uint payloadLength = ReadUInt32(header, 36);

                    if (width <= 0 || height <= 0 || payloadLength == 0 || payloadLength > MaxPayloadBytes)
                    {
                        FailProtocol($"帧头尺寸异常 {width}×{height}，长度 {payloadLength}，断开等重连");
                        return;
                    }
                    if (payloadLength != (long)width * height)
                    {
                        FailProtocol($"图像长度与尺寸不符：{width}×{height} 应为 {(long)width * height} 字节，实际 {payloadLength}，断开等重连");
                        return;
                    }

                    // 按头里的长度精确读完，中间不补任何填充，否则下一帧的头会错位
                    var payload = new byte[payloadLength];
                    if (!await ReadExactlyAsync(stream, payload, token)) return;

                    if (isFirstFrame)
                    {
                        isFirstFrame = false;
                        Report($"首帧已收：{width}×{height}，{payloadLength} 字节");
                    }

                    frame = new GrayImageFrame
                    {
                        Width = width,
                        Height = height,
                        Version = version,
                        MessageType = messageType,
                        Format = format,
                        CaptureTicks = captureTicks,
                        BeltSpeed = beltSpeed,
                        RequestId = requestId,
                        Pixels = payload
                    };
                }
                catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
                {
                    return;
                }

                if (frame.MessageType == MessageTypeCaptureResponse)
                {
                    if (frame.RequestId == 0)
                    {
                        Report("响应帧缺少 RequestId，已忽略");
                        continue;
                    }

                    if (CompletePending(frame.RequestId, frame))
                        Report($"收到请求 {frame.RequestId} 的响应帧：{frame.Width}×{frame.Height}");
                    else
                        Report($"收到未知或已过期请求 {frame.RequestId} 的响应帧，已忽略");
                }
                else
                {
                    // 普通飞拍帧没有 RequestId，永远不会被当成请求响应
                    FrameReceived?.Invoke(frame);
                }
            }
        }

        private void HandleAck(ushort stage, uint requestId, ushort result, ushort detail)
        {
            bool ok = result == 0;
            if (requestId == 0)
            {
                Report($"收到缺少 RequestId 的 CREP 应答（stage={stage}），已忽略");
                return;
            }

            switch (stage)
            {
                case AckStageWorkpiece:
                    if (ok)
                    {
                        bool reused = detail == 2;
                        var completed = CompleteCalibrationPending(requestId, new StartCalibrationResult
                        {
                            Success = true,
                            RequestId = requestId,
                            Reused = reused,
                            AckReceived = true
                        });
                        if (completed)
                            Report($"开始标定请求 {requestId} 完成：Unity 已{(reused ? "复用" : "生成")}吸嘴上的标定工件");
                        else
                            Report($"收到未知或已过期开始标定请求 {requestId} 的结果，已忽略");
                    }
                    else
                    {
                        string reason = DescribeFailureDetail(stage, detail);
                        string error = $"Unity 在吸嘴挂载点生成标定工件失败（RequestId={requestId}，{reason}）";
                        var completed = CompleteCalibrationPending(requestId, new StartCalibrationResult
                        {
                            Success = false,
                            RequestId = requestId,
                            AckReceived = true,
                            Error = error
                        });
                        if (completed)
                            Report($"开始标定请求 {requestId} 失败：{error}");
                        else
                            Report($"收到未知或已过期开始标定请求 {requestId} 的失败结果，已忽略");
                    }
                    break;

                case AckStageRelease:
                case AckStagePick:
                    {
                        bool isRelease = stage == AckStageRelease;
                        string label = isRelease ? "释放标定工件" : "吸起标定工件";
                        if (ok)
                        {
                            var completed = CompleteCalibrationAction(requestId, stage, new CalibrationActionResult
                            {
                                Success = true,
                                RequestId = requestId,
                                AckReceived = true
                            });
                            if (completed)
                                Report($"{(isRelease ? "放置" : "吸起")}标定工件请求 {requestId} 完成");
                            else
                                Report($"收到未知、阶段不符或已过期的{label}请求 {requestId} 的结果，已忽略");
                        }
                        else
                        {
                            string reason = DescribeFailureDetail(stage, detail);
                            string error = $"Unity {label}失败（RequestId={requestId}，{reason}）";
                            var completed = CompleteCalibrationAction(requestId, stage, new CalibrationActionResult
                            {
                                Success = false,
                                RequestId = requestId,
                                AckReceived = true,
                                Error = error
                            });
                            if (completed)
                                Report($"{label}请求 {requestId} 失败：{error}");
                            else
                                Report($"收到未知、阶段不符或已过期的{label}请求 {requestId} 的失败结果，已忽略");
                        }
                    }
                    break;

                case AckStageProductionPick:
                case AckStageProductionRelease:
                case AckStageMarkNg:
                    {
                        bool isPick = stage == AckStageProductionPick;
                        bool isRelease = stage == AckStageProductionRelease;
                        string label = isPick ? "生产吸取工件" : isRelease ? "生产释放工件" : "标记下一件 NG";
                        if (ok)
                        {
                            var completed = CompleteProductionAction(requestId, stage, new ProductionActionResult
                            {
                                Success = true,
                                RequestId = requestId,
                                AckReceived = true
                            });
                            if (completed)
                                Report($"{label}请求 {requestId} 完成");
                            else
                                Report($"收到未知、阶段不符或已过期的{label}请求 {requestId} 的结果，已忽略");
                        }
                        else
                        {
                            string reason = DescribeProductionFailureDetail(stage, detail);
                            string error = $"Unity {label}失败（RequestId={requestId}，{reason}）";
                            var completed = CompleteProductionAction(requestId, stage, new ProductionActionResult
                            {
                                Success = false,
                                RequestId = requestId,
                                AckReceived = true,
                                Error = error
                            });
                            if (completed)
                                Report($"{label}请求 {requestId} 失败：{error}");
                            else
                                Report($"收到未知、阶段不符或已过期的{label}请求 {requestId} 的失败结果，已忽略");
                        }
                    }
                    break;

                case AckStageCapture:
                    if (!ok)
                        FailCapturePending(requestId, $"Unity 拍照失败（RequestId={requestId}，请查看 Unity 面板）");
                    break;

                case AckStageImage:
                    if (!ok)
                    {
                        string reason = detail == 3 ? "图像发送异常" : "图像入队失败或队列已满";
                        FailCapturePending(requestId, $"Unity 图像发送失败（RequestId={requestId}，{reason}）");
                    }
                    break;

                case AckStageRequestReceived:
                    break;

                default:
                    if (!ok) Report($"Unity 返回失败应答：stage={stage}，RequestId={requestId}");
                    break;
            }
        }

        private static string DescribeFailureDetail(ushort stage, ushort detail)
        {
            if (stage == AckStageWorkpiece)
            {
                return detail switch
                {
                    1 => "配置错误：缺少吸嘴挂载点或标定工件预制体",
                    2 => "Instantiate 未生成对象",
                    3 => "生成后未挂到吸嘴挂载点",
                    4 => "重复 RequestId，且对应工件已放置在传送带",
                    _ => $"未知错误（detail={detail}）"
                };
            }

            return detail switch
            {
                1 => "没有可操作的标定工件",
                2 => "标定工件状态不符（重复放置或已在吸嘴）",
                3 => "吸嘴挂载点配置错误或内部异常",
                4 => "重复 RequestId，该请求已处理",
                _ => $"未知错误（detail={detail}）"
            };
        }

        private static string DescribeProductionFailureDetail(ushort stage, ushort detail)
        {
            if (stage == AckStageProductionPick)
            {
                return detail switch
                {
                    1 => "抓取点附近没有传送带上的普通工件",
                    2 => "状态不符（吸嘴已持有工件或重复请求）",
                    3 => "吸嘴挂载点/配置错误或内部异常",
                    4 => "真空吸取检查失败（仿真真空未建立，工件仍在传送带）",
                    5 => "最近工件超出抓取容差",
                    _ => $"未知错误（detail={detail}）"
                };
            }
            if (stage == AckStageProductionRelease)
            {
                return detail switch
                {
                    1 => "吸嘴上没有可释放的工件",
                    2 => "工件未挂在吸嘴上（状态不符）",
                    3 => "吸嘴挂载点/内部错误",
                    _ => $"未知错误（detail={detail}）"
                };
            }
            return detail switch
            {
                1 => "配置错误（传送带/触发线/工件预制体缺失）",
                _ => $"未知错误（detail={detail}）"
            };
        }

        private static byte[] BuildRequest(uint requestId, ushort messageType, uint flags = 0)
        {
            var request = new byte[RequestHeaderSize];
            request[0] = (byte)'C';
            request[1] = (byte)'R';
            request[2] = (byte)'E';
            request[3] = (byte)'Q';
            BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(4), ProtocolVersion);
            BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), messageType);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(8), requestId);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(12), flags);
            return request;
        }

        private bool CompletePending(uint requestId, GrayImageFrame frame)
        {
            TaskCompletionSource<CaptureRequestResult>? pending;
            lock (_gate)
            {
                if (!_pending.Remove(requestId, out pending)) return false;
            }

            pending.TrySetResult(new CaptureRequestResult { Frame = frame, RequestId = requestId, AckReceived = true });
            return true;
        }

        private bool CompleteCalibrationPending(uint requestId, StartCalibrationResult result)
        {
            TaskCompletionSource<StartCalibrationResult>? pending;
            lock (_gate)
            {
                if (!_pendingCalibration.Remove(requestId, out pending)) return false;
            }

            pending.TrySetResult(result);
            return true;
        }

        private bool CompleteCalibrationAction(uint requestId, ushort stage, CalibrationActionResult result)
        {
            TaskCompletionSource<CalibrationActionResult>? pending;
            lock (_gate)
            {
                if (!_pendingCalibrationActions.TryGetValue(requestId, out var action)) return false;
                if (action.ExpectedStage != stage) return false;
                _pendingCalibrationActions.Remove(requestId);
                pending = action.Completion;
            }

            pending.TrySetResult(result);
            return true;
        }

        private bool CompleteProductionAction(uint requestId, ushort stage, ProductionActionResult result)
        {
            TaskCompletionSource<ProductionActionResult>? pending;
            lock (_gate)
            {
                if (!_pendingProductionActions.TryGetValue(requestId, out var action)) return false;
                if (action.ExpectedStage != stage) return false;
                _pendingProductionActions.Remove(requestId);
                pending = action.Completion;
            }

            pending.TrySetResult(result);
            return true;
        }

        private bool FailCapturePending(uint requestId, string error)
        {
            TaskCompletionSource<CaptureRequestResult>? pending;
            lock (_gate)
            {
                if (!_pending.Remove(requestId, out pending)) return false;
            }

            pending.TrySetResult(new CaptureRequestResult { RequestId = requestId, AckReceived = true, Error = error });
            return true;
        }

        private void RemovePending(uint requestId)
        {
            lock (_gate) _pending.Remove(requestId);
        }

        private void RemoveCalibrationPending(uint requestId)
        {
            lock (_gate) _pendingCalibration.Remove(requestId);
        }

        private void RemoveCalibrationAction(uint requestId)
        {
            lock (_gate) _pendingCalibrationActions.Remove(requestId);
        }

        private void RemoveProductionAction(uint requestId)
        {
            lock (_gate) _pendingProductionActions.Remove(requestId);
        }

        private void FailPending(string reason)
        {
            List<KeyValuePair<uint, TaskCompletionSource<CaptureRequestResult>>> failedCapture;
            List<KeyValuePair<uint, TaskCompletionSource<StartCalibrationResult>>> failedCalibration;
            List<KeyValuePair<uint, PendingCalibrationAction>> failedActions;
            List<KeyValuePair<uint, PendingProductionAction>> failedProductionActions;
            lock (_gate)
            {
                failedCapture = _pending.ToList();
                _pending.Clear();
                failedCalibration = _pendingCalibration.ToList();
                _pendingCalibration.Clear();
                failedActions = _pendingCalibrationActions.ToList();
                _pendingCalibrationActions.Clear();
                failedProductionActions = _pendingProductionActions.ToList();
                _pendingProductionActions.Clear();
            }

            foreach (var pair in failedCapture)
            {
                pair.Value.TrySetResult(new CaptureRequestResult
                {
                    RequestId = pair.Key,
                    Error = $"{reason}，请求未完成（RequestId={pair.Key}）"
                });
            }

            foreach (var pair in failedCalibration)
            {
                pair.Value.TrySetResult(new StartCalibrationResult
                {
                    RequestId = pair.Key,
                    Error = $"{reason}，开始标定未完成（RequestId={pair.Key}）"
                });
            }

            foreach (var pair in failedActions)
            {
                pair.Value.Completion.TrySetResult(new CalibrationActionResult
                {
                    RequestId = pair.Key,
                    Error = $"{reason}，{pair.Value.ActionLabel}未完成（RequestId={pair.Key}）"
                });
            }

            foreach (var pair in failedProductionActions)
            {
                pair.Value.Completion.TrySetResult(new ProductionActionResult
                {
                    RequestId = pair.Key,
                    Error = $"{reason}，{pair.Value.ActionLabel}未完成（RequestId={pair.Key}）"
                });
            }
        }

        private void CloseStream(NetworkStream stream)
        {
            TcpClient? client;
            lock (_gate)
            {
                if (!ReferenceEquals(_stream, stream)) return;
                client = _client;
                _stream = null;
                _client = null;
            }

            try { client?.Close(); }
            catch (Exception) { }
        }

        // NetworkStream 一次 Read 不保证读满，循环补齐；读不到字节就是对端关了连接
        private static async Task<bool> ReadExactlyAsync(NetworkStream stream, byte[] buffer, CancellationToken token)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(offset), token);
                if (read == 0) return false;
                offset += read;
            }

            return true;
        }

        private static ushort ReadUInt16(byte[] buffer, int offset) =>
            BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset));

        private static uint ReadUInt32(byte[] buffer, int offset) =>
            BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset));

        private static int ReadInt32(byte[] buffer, int offset) =>
            BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset));

        private static long ReadInt64(byte[] buffer, int offset) =>
            BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(offset));

        private void FailProtocol(string reason)
        {
            Report(reason);
            FailPending(reason);
        }

        private void Report(string message) => Message?.Invoke(message);
    }
}
