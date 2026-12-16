using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace UnityBridge
{
    // 位置从哪来由调用方给：上位机传自己的控制器读取方法，这里只管组帧和发送
    public delegate bool TryReadAxes(out float x, out float y, out float z, out float v);

    // TCP 服务端：常驻监听，只接一个客户端，断开后回到监听
    // 发的是机器绝对坐标：Unity 场景原点 = 机器零点，连上后第一帧就把龙门架放到机器当前位置
    // V 是皮带速度，Unity 连上后只认这个值，不发皮带就是停的
    public sealed class PositionServer
    {
        private const int SendPeriodMs = 20;

        private readonly int _port;
        private readonly TryReadAxes _readAxes;

        // 跨连接累计，断线重连后继续涨，和 Unity 面板的帧数口径一致
        private long _totalFrames;

        // 状态文字在后台线程触发，界面那边要自己切回 UI 线程
        public event Action<string>? Message;

        public PositionServer(int port, TryReadAxes readAxes)
        {
            _port = port;
            _readAxes = readAxes;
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
                    // 不关 Nagle 的话，一帧只有三十来个字节，会被攒 40ms 才发出去
                    client.NoDelay = true;
                    Report($"Unity 已连接：{client.Client.RemoteEndPoint}");
                    await SendAsync(client, token);
                    Report("Unity 已断开，继续监听");
                }
            }

            listener.Stop();
        }

        private async Task SendAsync(TcpClient client, CancellationToken token)
        {
            NetworkStream stream = client.GetStream();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(SendPeriodMs));

            bool isFirstFrame = true;
            int frames = 0;
            var clock = Stopwatch.StartNew();

            while (await timer.WaitForNextTickAsync(token))
            {
                if (!_readAxes(out float x, out float y, out float z, out float v)) continue;

                // 小数点必须是 . ，跟系统区域设置无关，否则 Unity 那边解析不了
                string frame = string.Format(
                    CultureInfo.InvariantCulture,
                    "X={0:F3},Y={1:F3},Z={2:F3},V={3:F3}\n",
                    x, y, z, v);

                try
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(frame), token);
                }
                catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
                {
                    return;
                }

                if (isFirstFrame)
                {
                    isFirstFrame = false;
                    Report($"首帧已发（机器绝对坐标）：{frame.TrimEnd()}");
                }

                frames++;
                long totalFrames = Interlocked.Increment(ref _totalFrames);
                if (clock.ElapsedMilliseconds >= 1000)
                {
                    Report($"每秒 {frames} 帧，累计 {totalFrames} 帧，最新帧 {frame.TrimEnd()}");
                    frames = 0;
                    clock.Restart();
                }
            }
        }

        private void Report(string message) => Message?.Invoke(message);
    }
}
