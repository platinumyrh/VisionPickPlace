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
        private string _distanceText = "10";

        [ObservableProperty]
        private string _speedText = "50";

        [ObservableProperty]
        private string _accelText = "100";

        [ObservableProperty]
        private string _decelText = "100";

        [ObservableProperty]
        private string _moveText = "";

        [ObservableProperty]
        private string _actionText = "";

        [ObservableProperty]
        private string _paramText = "";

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
            MoveRelCommand.NotifyCanExecuteChanged();
            EmergencyStopCommand.NotifyCanExecuteChanged();
            PauseCommand.NotifyCanExecuteChanged();
            ResumeCommand.NotifyCanExecuteChanged();
            EnableAxisCommand.NotifyCanExecuteChanged();
            DisableAxisCommand.NotifyCanExecuteChanged();
            ReadParamsCommand.NotifyCanExecuteChanged();
            WriteParamsCommand.NotifyCanExecuteChanged();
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
            ActionText = "";
            ParamText = "";
            ShowUnavailable("未连接");
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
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

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void MoveRel()
        {
            if (!float.TryParse(DistanceText, out float distance) || !float.IsFinite(distance) ||
                !float.TryParse(SpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                MoveText = "请输入有效的相对距离（可正可负），速度必须大于 0";
                return;
            }

            int error = MotionService.SetSpeed(SelectedAxis, speed);
            if (error != 0)
            {
                MoveText = $"设置速度失败，错误码 {error}";
                return;
            }

            error = MotionService.MoveRel(SelectedAxis, distance);
            MoveText = error == 0
                ? $"已下发相对移动：轴 {SelectedAxis} 移动 {distance}，右侧实时显示运动过程"
                : $"相对移动失败，错误码 {error}";
        }

        // 急停对所有轴生效，所以不跟所选轴走
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void EmergencyStop()
        {
            int error = MotionService.RapidStop();
            ActionText = error == 0
                ? "已下发急停：取消当前运动和缓冲运动。等表格显示「停止」再下发移动；若此前点过暂停，需再点一次急停才能解除暂停状态"
                : $"急停失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void Pause()
        {
            int error = MotionService.Pause(SelectedAxis);
            ActionText = error == 0
                ? $"轴 {SelectedAxis} 已暂停，点「继续」恢复"
                : $"暂停失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void Resume()
        {
            int error = MotionService.Resume(SelectedAxis);
            ActionText = error == 0
                ? $"轴 {SelectedAxis} 已继续"
                : $"继续失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void EnableAxis()
        {
            int error = MotionService.SetAxisEnable(SelectedAxis, true);
            ActionText = error == 0 ? $"轴 {SelectedAxis} 已使能" : $"使能失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void DisableAxis()
        {
            int error = MotionService.SetAxisEnable(SelectedAxis, false);
            ActionText = error == 0 ? $"轴 {SelectedAxis} 已关闭使能" : $"关闭使能失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ReadParams()
        {
            int error = MotionService.GetSpeed(SelectedAxis, out float speed);
            if (error != 0)
            {
                ParamText = $"读取速度失败，错误码 {error}";
                return;
            }

            error = MotionService.GetAccel(SelectedAxis, out float accel);
            if (error != 0)
            {
                ParamText = $"读取加速度失败，错误码 {error}";
                return;
            }

            error = MotionService.GetDecel(SelectedAxis, out float decel);
            if (error != 0)
            {
                ParamText = $"读取减速度失败，错误码 {error}";
                return;
            }

            SpeedText = speed.ToString("F2");
            AccelText = accel.ToString("F2");
            DecelText = decel.ToString("F2");
            ParamText = $"轴 {SelectedAxis} 当前：速度 {speed:F2}、加速度 {accel:F2}、减速度 {decel:F2}（已填入输入框）";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void WriteParams()
        {
            if (!float.TryParse(AccelText, out float accel) || !float.IsFinite(accel) || accel <= 0 ||
                !float.TryParse(DecelText, out float decel) || !float.IsFinite(decel) || decel <= 0)
            {
                ParamText = "加速度、减速度必须是大于 0 的数";
                return;
            }

            int error = MotionService.SetAccel(SelectedAxis, accel);
            if (error != 0)
            {
                ParamText = $"写入加速度失败，错误码 {error}";
                return;
            }

            error = MotionService.SetDecel(SelectedAxis, decel);
            ParamText = error == 0
                ? $"轴 {SelectedAxis} 已写入：加速度 {accel}、减速度 {decel}（速度在「单轴」页随移动指令一起写入）"
                : $"写入减速度失败，错误码 {error}";
        }

        private bool CanConnect() => !MotionService.IsConnected;
        private bool CanDisconnect() => MotionService.IsConnected;
        private bool CanOperate() => MotionService.IsConnected;

        private void ShowUnavailable(string state)
        {
            foreach (var row in AxisRows)
            {
                row.Position = "—";
                row.State = state;
                row.Status = "—";
                row.StatusText = "—";
                row.Enabled = "—";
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
                row.StatusText = AxisStatus.Describe(status);

                // 使能读失败不影响位置监控，只在格子里如实显示
                int enableError = MotionService.GetAxisEnable(row.Axis, out bool enabled);
                row.Enabled = enableError == 0 ? (enabled ? "已使能" : "未使能") : $"读取失败 {enableError}";
            }

            MonitorText = $"最近刷新：{DateTime.Now:HH:mm:ss.fff}";
        }
    }
}
