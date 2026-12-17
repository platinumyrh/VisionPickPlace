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
        private const int IoCount = 16;

        private readonly DispatcherTimer _timer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };

        private readonly UnitySimulationHost _unityHost;

        public ControllerConnectionViewModel Connection { get; }
        public ProductionViewModel Production { get; }

        public ObservableCollection<AxisMonitorRow> AxisRows { get; } = new(
            MotionService.Axes.Select(axis => new AxisMonitorRow { Axis = axis.Axis, Name = axis.Name }));

        public ObservableCollection<IoInputPoint> InputPoints { get; } = new(
            Enumerable.Range(0, IoCount).Select(i => new IoInputPoint { Index = i, Name = $"IN{i}" }));

        public ObservableCollection<IoOutputPoint> OutputPoints { get; } = new(
            Enumerable.Range(0, IoCount).Select(i => new IoOutputPoint { Index = i, Name = $"OUT{i}" }));

        public string VacuumNote => "真空：由 Unity 仿真动作模拟，当前无独立控制器真空 IO 映射";

        [ObservableProperty]
        private string _refreshText = "等待连接";

        [ObservableProperty]
        private string _ioText = "IO 刷新：等待控制器连接";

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

        public MonitorViewModel(
            UnitySimulationHost unityHost,
            ProductionViewModel production,
            ControllerConnectionViewModel connection) : base("实时监控")
        {
            _unityHost = unityHost;
            Production = production;
            Connection = connection;
            _timer.Tick += (_, _) => Refresh();

            // ViewModel 在应用生命周期内只创建一次，事件只在这里订阅一次，切页不会重复订阅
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
            Connection.SyncFromService();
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

        // 飞拍图显示识别结果：轮廓、圆心、直径都画在图上，文字给具体数值和帧信息；坏帧只计数不换图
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

        // 只读状态刷新：控制器轴/IO 和 Unity 链路状态；飞拍图由 9001 收帧事件更新
        private void Refresh()
        {
            if (!Connection.IsConnected)
            {
                RefreshText = "等待连接";
                ShowUnavailable("未连接");
                return;
            }

            if (!MotionService.IsConnected)
            {
                Connection.DisconnectAfterReadError("控制器连接已断开，请重新连接");
                RefreshText = "等待连接";
                ShowUnavailable("未连接");
                return;
            }

            foreach (var row in AxisRows)
            {
                int error = MotionService.GetAxisState(row.Axis, out float position, out bool isIdle, out int status);
                if (error != 0)
                {
                    Connection.DisconnectAfterReadError(
                        $"{row.Name} 轴读取失败，错误码 {error}；连接已关闭，请重新连接");
                    RefreshText = "等待连接";
                    ShowUnavailable("读取失败");
                    return;
                }

                row.Position = position.ToString("F3");
                row.State = isIdle ? "停止" : "运动中";
                row.Status = $"0x{status:X8}";
                row.StatusText = AxisStatus.Describe(status);

                int mposError = MotionService.GetMpos(row.Axis, out float mpos);
                row.Mpos = mposError == 0 ? mpos.ToString("F3") : $"读取失败 {mposError}";

                int unitError = MotionService.GetUnits(row.Axis, out float units);
                row.Unit = unitError == 0 ? units.ToString("0.###") : $"读取失败 {unitError}";

                // 使能读失败不影响位置监控，只在格子里如实显示
                int enableError = MotionService.GetAxisEnable(row.Axis, out bool enabled);
                row.Enabled = enableError == 0 ? (enabled ? "已使能" : "未使能") : $"读取失败 {enableError}";
            }

            RefreshIo();
            RefreshText = $"最近刷新：{DateTime.Now:HH:mm:ss.fff}";
        }

        private void RefreshIo()
        {
            int error = MotionService.ReadInputMask(0, IoCount, out int inputMask);
            if (error != 0)
            {
                IoText = $"读取输入失败，错误码 {error}";
                return;
            }

            for (int i = 0; i < IoCount; i++)
            {
                InputPoints[i].Value = ((inputMask >> i) & 1).ToString();
            }

            error = MotionService.ReadOutputMask(0, IoCount, out uint outputMask);
            if (error != 0)
            {
                IoText = $"读取输出失败，错误码 {error}";
                return;
            }

            for (int i = 0; i < IoCount; i++)
            {
                OutputPoints[i].IsOn = ((outputMask >> i) & 1) != 0;
            }

            IoText = $"IO 刷新：{DateTime.Now:HH:mm:ss.fff}（16 路输入 / 16 路输出）";
        }

        private void ShowUnavailable(string state)
        {
            foreach (var row in AxisRows)
            {
                row.Position = "—";
                row.Mpos = "—";
                row.Unit = "—";
                row.State = state;
                row.Status = "—";
                row.StatusText = "—";
                row.Enabled = "—";
            }

            foreach (var point in InputPoints)
            {
                point.Value = "—";
            }

            foreach (var point in OutputPoints)
            {
                point.IsOn = false;
            }

            IoText = "IO 刷新：等待控制器连接";
        }
    }
}
