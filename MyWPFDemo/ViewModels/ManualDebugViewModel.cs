using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels
{
    public partial class ManualDebugViewModel : PageViewModelBase
    {
        private readonly DispatcherTimer _timer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };

        public ObservableCollection<AxisMonitorRow> AxisRows { get; } = new(
            MotionService.Axes.Select(axis => new AxisMonitorRow { Axis = axis.Axis, Name = axis.Name }));

        public IReadOnlyList<object> AxisOptions { get; } = MotionService.Axes
            .Select(axis => (object)new { axis.Axis, Label = $"{axis.Name}（{axis.Axis}）" })
            .ToList();

        [ObservableProperty]
        private string _ip = "127.0.0.1";

        [ObservableProperty]
        private string _connectText = "未连接";

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private int _selectedAxis;

        [ObservableProperty]
        private string _targetText = "100";

        [ObservableProperty]
        private string _speedText = "50";

        [ObservableProperty]
        private string _moveText = "";

        [ObservableProperty]
        private string _monitorText = "";

        // 连接上以后 IP 就不该再改了
        public bool CanEditIp => !IsConnected;

        public ManualDebugViewModel() : base("手动调试")
        {
            _timer.Tick += (_, _) => Refresh();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            OnPropertyChanged(nameof(CanEditIp));
            ConnectCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
            MoveCommand.NotifyCanExecuteChanged();
        }

        // 页面加载时调：按当前连接状态恢复显示，并决定要不要开始刷新
        public void Start()
        {
            IsConnected = MotionService.IsConnected;
            ConnectText = IsConnected ? "已连接" : "未连接";
            Refresh();
            if (IsConnected) _timer.Start();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        [RelayCommand(CanExecute = nameof(CanConnect))]
        private void Connect()
        {
            int error = MotionService.Connect(Ip.Trim());
            IsConnected = MotionService.IsConnected;
            ConnectText = IsConnected ? "已连接" : $"连接失败，错误码 {error}";
            Refresh();
            if (IsConnected) _timer.Start();
        }

        [RelayCommand(CanExecute = nameof(CanDisconnect))]
        private void Disconnect()
        {
            _timer.Stop();
            int error = MotionService.Disconnect();
            IsConnected = MotionService.IsConnected;
            ConnectText = $"已断开（返回值 {error}）";
            MoveText = "";
            ShowUnavailable("未连接");
        }

        [RelayCommand(CanExecute = nameof(CanMove))]
        private void Move()
        {
            if (!float.TryParse(TargetText, out float target) || !float.IsFinite(target) ||
                !float.TryParse(SpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                MoveText = "请选择轴并输入有效的目标位置，速度必须大于 0";
                return;
            }

            int error = MotionService.SetSpeed(SelectedAxis, speed);
            if (error != 0)
            {
                MoveText = $"设置速度失败，错误码 {error}";
                return;
            }

            error = MotionService.MoveAbs(new[] { SelectedAxis }, new[] { target });
            MoveText = error == 0
                ? $"已下发移动指令：轴 {SelectedAxis} → {target}，右侧实时显示运动过程"
                : $"移动失败，错误码 {error}";
        }

        private bool CanConnect() => !MotionService.IsConnected;
        private bool CanDisconnect() => MotionService.IsConnected;
        private bool CanMove() => MotionService.IsConnected;

        private void ShowUnavailable(string state)
        {
            foreach (var row in AxisRows)
            {
                row.Position = "—";
                row.State = state;
                row.Status = "—";
            }
            MonitorText = "刷新已停止";
        }

        private void Refresh()
        {
            if (!MotionService.IsConnected)
            {
                _timer.Stop();
                ShowUnavailable("未连接");
                return;
            }

            foreach (var row in AxisRows)
            {
                int error = MotionService.GetAxisState(row.Axis, out float position, out bool isIdle, out int status);
                if (error != 0)
                {
                    _timer.Stop();
                    MotionService.Disconnect();
                    IsConnected = false;
                    ShowUnavailable("读取失败");
                    ConnectText = $"{row.Name} 轴读取失败，错误码 {error}；连接已关闭，请重新连接";
                    return;
                }

                row.Position = position.ToString("F3");
                row.State = isIdle ? "停止" : "运动中";
                row.Status = $"0x{status:X8}";
            }

            MonitorText = $"最近刷新：{DateTime.Now:HH:mm:ss.fff}";
        }
    }
}
