using UnityBridge;

namespace MyWPFDemo.Service
{
    // 9000/9001 两个服务端的启动、停止和状态集中管理：
    // 监控页负责开关，标定页通过同一个实例发送拍照请求
    public class UnitySimulationHost
    {
        public const int PositionPort = 9000;
        public const int ImagePort = 9001;

        private CancellationTokenSource? _token;
        private ImageServer? _imageServer;

        public bool IsRunning => _token != null;

        public bool IsImageConnected => _imageServer?.IsConnected ?? false;

        public event Action<bool>? RunningChanged;
        public event Action<string>? UnityStatusChanged;
        public event Action<string>? PositionStatusChanged;
        public event Action<string>? ImageStatusChanged;
        public event Action<GrayImageFrame>? FrameReceived;

        public bool Start(out string error)
        {
            error = "";
            if (_token != null) return true;

            if (!MotionService.IsConnected)
            {
                error = "请先在「实时监控」页连接控制器";
                return false;
            }

            var positionServer = new PositionServer(PositionPort, MotionService.TryReadAxes);
            positionServer.Message += message => PositionStatusChanged?.Invoke(message);

            var imageServer = new ImageServer(ImagePort);
            imageServer.Message += message => ImageStatusChanged?.Invoke(message);
            imageServer.FrameReceived += frame => FrameReceived?.Invoke(frame);

            var token = new CancellationTokenSource();
            _token = token;
            _imageServer = imageServer;

            UnityStatusChanged?.Invoke("正在启动监听…");
            PositionStatusChanged?.Invoke("位置链路：正在启动监听 9000…");
            ImageStatusChanged?.Invoke("图像链路：正在启动监听 9001…");
            RunningChanged?.Invoke(true);

            _ = Task.Run(() => RunAsync(positionServer, imageServer, token));
            return true;
        }

        public void Stop()
        {
            _token?.Cancel();
        }

        public async Task<CaptureRequestResult> RequestCaptureAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new CaptureRequestResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.RequestCaptureAsync(timeout, cancellationToken);
        }

        public async Task<StartCalibrationResult> StartCalibrationAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new StartCalibrationResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.StartCalibrationAsync(timeout, cancellationToken);
        }

        public async Task<CalibrationActionResult> ReleaseCalibrationWorkpieceAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new CalibrationActionResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.ReleaseCalibrationWorkpieceAsync(timeout, cancellationToken);
        }

        public async Task<CalibrationActionResult> PickCalibrationWorkpieceAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new CalibrationActionResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.PickCalibrationWorkpieceAsync(timeout, cancellationToken);
        }

        public async Task<ProductionActionResult> PickProductionWorkpieceAsync(
            TimeSpan timeout, bool forceVacuumFailure, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new ProductionActionResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.PickProductionWorkpieceAsync(timeout, forceVacuumFailure, cancellationToken);
        }

        public async Task<ProductionActionResult> ReleaseProductionWorkpieceAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new ProductionActionResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.ReleaseProductionWorkpieceAsync(timeout, cancellationToken);
        }

        public async Task<ProductionActionResult> SetNextProductionNgAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var server = _imageServer;
            if (server == null)
            {
                return new ProductionActionResult
                {
                    Error = "Unity 图像链路未开启（请先在实时监控页开启 Unity 仿真）"
                };
            }

            return await server.SetNextProductionNgAsync(timeout, cancellationToken);
        }

        private async Task RunAsync(PositionServer positionServer, ImageServer imageServer, CancellationTokenSource token)
        {
            async Task<string?> RunOne(Func<CancellationToken, Task> run)
            {
                try
                {
                    await run(token.Token);
                    return null;
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
                catch (Exception e)
                {
                    // 一个端口起不来就把另一个也停掉，否则它会一直挂着没人管
                    token.Cancel();
                    return e.Message;
                }
            }

            var errors = await Task.WhenAll(
                RunOne(positionServer.RunAsync),
                RunOne(imageServer.RunAsync));
            string? error = errors.FirstOrDefault(e => e != null);

            if (ReferenceEquals(_token, token))
            {
                _token = null;
                _imageServer = null;
            }
            token.Dispose();

            UnityStatusChanged?.Invoke(error == null ? "已关闭" : $"仿真服务出错：{error}");
            PositionStatusChanged?.Invoke("位置链路：未监听");
            ImageStatusChanged?.Invoke("图像链路：未监听");
            RunningChanged?.Invoke(false);
        }
    }
}
