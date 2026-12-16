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

        private readonly UnitySimulationHost _unityHost;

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

        // Unity 场景里工件是亮目标落在暗背景上，默认不勾选；勾上会把整个背景当成工件
        [ObservableProperty]
        private bool _isDarkWorkpiece = false;

        private int _flyShotFrames;

        private int _badFlyShotFrames;

        public MonitorViewModel(UnitySimulationHost unityHost) : base("实时监控")
        {
            _unityHost = unityHost;
            _timer.Tick += (_, _) => Refresh();

            _unityHost.RunningChanged += running => RunOnUi(() =>
            {
                IsUnityRunning = running;
                UnityButtonText = running ? "关闭 Unity 仿真" : "开启 Unity 仿真";
            });
            _unityHost.UnityStatusChanged += message => RunOnUi(() => UnityStatus = message);
            _unityHost.PositionStatusChanged += message => RunOnUi(() => PositionLinkStatus = message);
            _unityHost.ImageStatusChanged += message => RunOnUi(() => ImageLinkStatus = message);
            _unityHost.FrameReceived += OnFlyShotReceived;
        }

        private static void RunOnUi(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null) dispatcher.Invoke(action);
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

        // 开和关同一个按钮：开着再点就是关，服务收尾后会通过事件把界面状态复位
        [RelayCommand]
        private void ToggleUnitySimulation()
        {
            if (_unityHost.IsRunning)
            {
                _unityHost.Stop();
                return;
            }

            if (!_unityHost.Start(out string error))
            {
                UnityStatus = error;
            }
        }

        // 转 Mat 和识别在收帧线程做，界面只接结果；识别慢的时候由 Unity 那边 4 帧的发送队列兜着
        private void OnFlyShotReceived(GrayImageFrame frame)
        {
            VisionService.TryRunMono8(frame.Pixels, frame.Width, frame.Height, IsDarkWorkpiece,
                out VisionResult? vision, out string error);
            RunOnUi(() => ShowFlyShot(frame, vision, error));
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
            }
            else
            {
                FlyShotImage = vision.Debug.ToBitmapSource();
                FlyShotText = info + "\n" + vision.Message;

                vision.Debug.Dispose();
                vision.Binary.Dispose();
            }

            ImageLinkStatus = $"图像链路：已连接，已收 {_flyShotFrames} 帧（坏帧 {_badFlyShotFrames}），" +
                              $"最近收帧 {DateTime.Now:HH:mm:ss.fff}";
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
