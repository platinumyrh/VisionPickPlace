using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace UnityBridge
{
    // 一帧飞拍图：头里的元信息 + Mono8 灰度像素（自上而下逐行，无压缩）
    public sealed class GrayImageFrame
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public ushort Version { get; init; }
        public ushort Format { get; init; }
        public long CaptureTicks { get; init; }
        public float BeltSpeed { get; init; }
        public byte[] Pixels { get; init; } = Array.Empty<byte>();
    }

    // TCP 服务端：常驻监听，只接一个客户端，断开后回到监听
    // 触发由 Unity 自己判，上位机只收图，不下发指令也不回 ack
    public sealed class ImageServer
    {
        private const int HeaderSize = 32;
        private const ushort SupportedVersion = 1;
        private const ushort Mono8Format = 1;

        // 头里的长度是对方给的，分配前先挡住离谱的值，免得一个坏头就把内存吃光
        private const int MaxPayloadBytes = 64 * 1024 * 1024;

        private readonly int _port;

        // 两个事件都在后台线程触发，界面那边要自己切回 UI 线程
        public event Action<string>? Message;
        public event Action<GrayImageFrame>? FrameReceived;

        public ImageServer(int port)
        {
            _port = port;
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
                    Report($"Unity 已连接：{client.Client.RemoteEndPoint}");
                    await ReceiveAsync(client, token);
                    Report("Unity 已断开，继续监听");
                }
            }

            listener.Stop();
        }

        private async Task ReceiveAsync(TcpClient client, CancellationToken token)
        {
            NetworkStream stream = client.GetStream();
            var header = new byte[HeaderSize];
            bool isFirstFrame = true;

            while (true)
            {
                GrayImageFrame frame;
                try
                {
                    if (!await ReadExactlyAsync(stream, header, token)) return;

                    if (header[0] != (byte)'G' || header[1] != (byte)'I' || header[2] != (byte)'M' || header[3] != (byte)'G')
                    {
                        Report("帧头不是 GIMG，无法继续对齐，断开等重连");
                        return;
                    }

                    ushort version = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4));
                    ushort format = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6));
                    if (version != SupportedVersion || format != Mono8Format)
                    {
                        Report($"不支持的帧头 version={version} format={format}，断开等重连");
                        return;
                    }

                    int width = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
                    int height = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12));
                    long captureTicks = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(16));
                    float beltSpeed = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24)));
                    int payloadLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(28));

                    if (width <= 0 || height <= 0 || payloadLength <= 0 || payloadLength > MaxPayloadBytes)
                    {
                        Report($"帧头尺寸异常 {width}×{height}，长度 {payloadLength}，断开等重连");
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
                        Format = format,
                        CaptureTicks = captureTicks,
                        BeltSpeed = beltSpeed,
                        Pixels = payload
                    };
                }
                catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
                {
                    return;
                }

                FrameReceived?.Invoke(frame);
            }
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

        private void Report(string message) => Message?.Invoke(message);
    }
}
