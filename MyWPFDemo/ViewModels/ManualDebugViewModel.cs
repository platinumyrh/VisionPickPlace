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
        private bool _useX = true;

        [ObservableProperty]
        private bool _useY = true;

        [ObservableProperty]
        private bool _useZ;

        [ObservableProperty]
        private string _goalXText = "100";

        [ObservableProperty]
        private string _goalYText = "50";

        [ObservableProperty]
        private string _goalZText = "0";

        [ObservableProperty]
        private string _midXText = "50";

        [ObservableProperty]
        private string _midYText = "50";

        [ObservableProperty]
        private string _arcEndXText = "100";

        [ObservableProperty]
        private string _arcEndYText = "0";

        [ObservableProperty]
        private string _interpSpeedText = "50";

        [ObservableProperty]
        private string _interpText = "";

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
            LineInterpCommand.NotifyCanExecuteChanged();
            ArcInterpCommand.NotifyCanExecuteChanged();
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
            InterpText = "";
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

        // 直线插补：勾选的轴按 X、Y、Z 顺序组成轴列表，列表第一个就是主轴，速度只写主轴
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void LineInterp()
        {
            var axes = new List<int>();
            var positions = new List<float>();

            if (UseX && !TryAddAxis(axes, positions, MotionService.AxisX, GoalXText, "X")) return;
            if (UseY && !TryAddAxis(axes, positions, MotionService.AxisY, GoalYText, "Y")) return;
            if (UseZ && !TryAddAxis(axes, positions, MotionService.AxisZ, GoalZText, "Z")) return;

            if (axes.Count < 2)
            {
                InterpText = "插补至少要两个轴，请勾选 X、Y、Z 中的两个或三个";
                return;
            }

            if (!float.TryParse(InterpSpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                InterpText = "插补速度必须是大于 0 的数";
                return;
            }

            int error = MotionService.SetSpeed(axes[0], speed);
            if (error != 0)
            {
                InterpText = $"设置主轴速度失败，错误码 {error}";
                return;
            }

            error = MotionService.MoveAbs(axes.ToArray(), positions.ToArray());
            InterpText = error == 0
                ? $"已下发直线插补：轴 {string.Join("、", axes)} → {string.Join("、", positions)}，主轴 {axes[0]} 速度 {speed}"
                : $"直线插补失败，错误码 {error}";
        }

        // 三点圆弧：手册规定只用轴列表前两个轴，所以固定 X、Y；起点是当前位置
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ArcInterp()
        {
            if (!float.TryParse(MidXText, out float midX) || !float.IsFinite(midX) ||
                !float.TryParse(MidYText, out float midY) || !float.IsFinite(midY) ||
                !float.TryParse(ArcEndXText, out float endX) || !float.IsFinite(endX) ||
                !float.TryParse(ArcEndYText, out float endY) || !float.IsFinite(endY))
            {
                InterpText = "中间点和终点必须都是有效数字";
                return;
            }

            if (!float.TryParse(InterpSpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                InterpText = "插补速度必须是大于 0 的数";
                return;
            }

            int error = MotionService.SetSpeed(MotionService.AxisX, speed);
            if (error != 0)
            {
                InterpText = $"设置主轴速度失败，错误码 {error}";
                return;
            }

            error = MotionService.MoveArc3Abs(new[] { MotionService.AxisX, MotionService.AxisY }, midX, midY, endX, endY);
            InterpText = error == 0
                ? $"已下发三点圆弧：起点为 X、Y 当前位置，中间点 ({midX}, {midY})，终点 ({endX}, {endY})，主轴 X 速度 {speed}"
                : $"三点圆弧失败，错误码 {error}";
        }

        // 解析失败时把提示写进 InterpText，返回 false 让调用方直接收手
        private bool TryAddAxis(List<int> axes, List<float> positions, int axis, string text, string name)
        {
            if (!float.TryParse(text, out float value) || !float.IsFinite(value))
            {
                InterpText = $"{name} 轴目标位置不是有效数字";
                return false;
            }

            axes.Add(axis);
            positions.Add(value);
            return true;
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
