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

        private const int UnityPort = 9000;

        private CancellationTokenSource? _unityToken;

        [ObservableProperty]
        private bool _isUnityRunning;

        [ObservableProperty]
        private string _unityButtonText = "开启 Unity 仿真";

        [ObservableProperty]
        private string _unityStatus = "未开启";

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

        // 开和关同一个按钮：开着再点就是关；关闭只发取消信号，界面状态由发帧任务收尾时统一复位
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

            var server = new PositionServer(UnityPort, MotionService.TryReadAxes);
            server.Message += message => Application.Current.Dispatcher.Invoke(() => UnityStatus = message);

            var token = new CancellationTokenSource();
            _unityToken = token;
            IsUnityRunning = true;
            UnityButtonText = "关闭 Unity 仿真";
            UnityStatus = "正在启动监听…";

            _ = Task.Run(async () =>
            {
                string? error = null;
                try
                {
                    await server.RunAsync(token.Token);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception e)
                {
                    error = e.Message;
                }

                Application.Current.Dispatcher.Invoke(() =>
                {
                    IsUnityRunning = false;
                    UnityButtonText = "开启 Unity 仿真";
                    UnityStatus = error == null ? "已关闭" : $"仿真服务出错：{error}";
                });
            });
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
