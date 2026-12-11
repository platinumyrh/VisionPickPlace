using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using MyWPFDemo.Vision;
using OpenCvSharp.WpfExtensions;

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
