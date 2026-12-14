using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using MyWPFDemo.Vision;
using OpenCvSharp.WpfExtensions;
using UnityBridge;

namespace MyWPFDemo.ViewModels
{
    public partial class MonitorViewModel : PageViewModelBase
    {
        private readonly DispatcherTimer _timer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };

        public ObservableCollection<AxisMonitorRow> AxisRows { get; } = new(
            MotionService.Axes.Select(axis => new AxisMonitorRow { Axis = axis.Axis, Name = axis.Name }));

        [ObservableProperty]
        private string _connectText = "控制器未连接";

        [ObservableProperty]
        private BitmapSource? _cameraImage;

        [ObservableProperty]
        private string _resultText = "";

        [ObservableProperty]
        private string _refreshText = "";

        private const int UnityPositionPort = 9000;
        private const int UnityImagePort = 9001;

        private CancellationTokenSource? _unityToken;

        [ObservableProperty]
        private bool _isUnityRunning;

        [ObservableProperty]
        private string _unityButtonText = "开启 Unity 仿真";

        [ObservableProperty]
        private string _unityStatus = "未开启";

        [ObservableProperty]
        private string _positionLinkStatus = "位置链路：未监听";

        [ObservableProperty]
        private string _imageLinkStatus = "图像链路：未监听";

        [ObservableProperty]
        private BitmapSource? _flyShotImage;

        [ObservableProperty]
        private string _flyShotText = "未收到飞拍图";

        // Unity 场景里工件比背景暗就勾上；二值化方向反了会把整个背景当成工件
        [ObservableProperty]
        private bool _isDarkWorkpiece = true;

        private int _flyShotFrames;

        private int _badFlyShotFrames;

        public MonitorViewModel() : base("实时监控")
        {
            _timer.Tick += (_, _) => Refresh();
        }

        public void Start()
        {
            Refresh();
            _timer.Start();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        // 开和关同一个按钮：开着再点就是关；关闭只发取消信号，界面状态由服务任务收尾时统一复位
        [RelayCommand]
        private void ToggleUnitySimulation()
        {
            if (IsUnityRunning)
            {
                _unityToken?.Cancel();
                return;
            }

            if (!MotionService.IsConnected)
            {
                UnityStatus = "请先在「手动调试」页连接控制器";
                return;
            }

            var positionServer = new PositionServer(UnityPositionPort, MotionService.TryReadAxes);
            positionServer.Message += message => Application.Current.Dispatcher.Invoke(() => PositionLinkStatus = message);

            var imageServer = new ImageServer(UnityImagePort);
            imageServer.Message += message => Application.Current.Dispatcher.Invoke(() => ImageLinkStatus = message);
            imageServer.FrameReceived += frame =>
            {
                // 转 Mat 和识别在收帧线程做，界面只接结果；识别慢的时候由 Unity 那边 4 帧的发送队列兜着
                VisionService.TryRunMono8(frame.Pixels, frame.Width, frame.Height, IsDarkWorkpiece,
                    out VisionResult? vision, out string error);
                Application.Current.Dispatcher.Invoke(() =>
                {
                    ImageLinkStatus = $"图像链路：已连接，最近收帧 {DateTime.Now:HH:mm:ss.fff}";
                    ShowFlyShot(frame, vision, error);
                });
            };

            var token = new CancellationTokenSource();
            _unityToken = token;
            IsUnityRunning = true;
            UnityButtonText = "关闭 Unity 仿真";
            UnityStatus = "正在启动监听…";
            PositionLinkStatus = "位置链路：正在启动监听 9000…";
            ImageLinkStatus = "图像链路：正在启动监听 9001…";

            _ = Task.Run(() => RunUnityServersAsync(positionServer, imageServer, token));
        }

        private async Task RunUnityServersAsync(PositionServer positionServer, ImageServer imageServer, CancellationTokenSource token)
        {
            async Task<string?> RunAsync(Func<CancellationToken, Task> run)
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
                RunAsync(positionServer.RunAsync),
                RunAsync(imageServer.RunAsync));

            string? error = errors.FirstOrDefault(e => e != null);

            Application.Current.Dispatcher.Invoke(() =>
            {
                IsUnityRunning = false;
                UnityButtonText = "开启 Unity 仿真";
                UnityStatus = error == null ? "已关闭" : $"仿真服务出错：{error}";
                PositionLinkStatus = "位置链路：未监听";
                ImageLinkStatus = "图像链路：未监听";
            });
        }

        // 飞拍图显示识别结果：轮廓、圆心、直径都画在图上，文字给具体数值；坏帧只计数不换图
        private void ShowFlyShot(GrayImageFrame frame, VisionResult? vision, string error)
        {
            _flyShotFrames++;
            var capturedAt = new DateTime(frame.CaptureTicks, DateTimeKind.Utc).ToLocalTime();
            string info =
                $"已收 {_flyShotFrames} 帧（坏帧 {_badFlyShotFrames}），最近接收 {DateTime.Now:HH:mm:ss.fff}\n" +
                $"{frame.Width}×{frame.Height}，Mono8（format={frame.Format}，version={frame.Version}）\n" +
                $"抓拍 {capturedAt:HH:mm:ss.fff}，皮带 {frame.BeltSpeed:F1} mm/s";

            if (vision == null)
            {
                _badFlyShotFrames++;
                FlyShotText = info + "\n" + error;
                return;
            }

            FlyShotImage = vision.Debug.ToBitmapSource();
            FlyShotText = info + "\n" + vision.Message;

            vision.Debug.Dispose();
            vision.Binary.Dispose();
        }

        // 只读：位置从控制器读，图由仿真相机按当前 X/Y 位置拍，界面不推算也不下发指令
        private void Refresh()
        {
            if (!MotionService.IsConnected)
            {
                foreach (var row in AxisRows)
                {
                    row.Position = "—";
                    row.State = "未连接";
                    row.Status = "—";
                }

                ConnectText = "控制器未连接";
                CameraImage = null;
                ResultText = "";
                RefreshText = "等待连接";
                return;
            }

            ConnectText = "控制器已连接";

            foreach (var row in AxisRows)
            {
                int error = MotionService.GetAxisState(row.Axis, out float position, out bool isIdle, out int status);
                if (error != 0)
                {
                    ConnectText = $"{row.Name} 轴读取失败，错误码 {error}";
                    return;
                }

                row.Position = position.ToString("F3");
                row.State = isIdle ? "停止" : "运动中";
                row.Status = $"0x{status:X8}";
            }

            MotionService.GetAxisPos(MotionService.AxisX, out float x);
            MotionService.GetAxisPos(MotionService.AxisY, out float y);

            using var image = SimulatedCamera.Capture(x, y);
            var vision = VisionService.Run(image, darkObject: true);

            CameraImage = vision.Debug.ToBitmapSource();
            ResultText = vision.Circle == null
                ? vision.Message
                : $"{vision.Message}\n\n拍照时轴位置 X={x:F3}  Y={y:F3}";

            vision.Debug.Dispose();
            vision.Binary.Dispose();

            RefreshText = $"最近刷新：{DateTime.Now:HH:mm:ss.fff}";
        }
    }
}
