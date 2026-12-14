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

        private const int IoCount = 16;

        // 每次往返要占 4 条缓冲指令，控制器缓冲一般是 4096 段（型号不同会变），次数封顶留足余量
        private const int MaxReciprocateCount = 200;

        // 传送带连续运行时位置一直涨，涨到这个值就把指令坐标清零，免得数值越涨越大
        private const float ConveyorWrapPosition = 2000f;

        public ObservableCollection<IoInputPoint> InputPoints { get; } = new(
            Enumerable.Range(0, IoCount).Select(i => new IoInputPoint { Index = i, Name = $"IN{i}" }));

        public ObservableCollection<IoOutputPoint> OutputPoints { get; } = new(
            Enumerable.Range(0, IoCount).Select(i => new IoOutputPoint { Index = i, Name = $"OUT{i}" }));

        [ObservableProperty]
        private string _ip = "127.0.0.1";

        [ObservableProperty]
        private string _connectText = "未连接";

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private int _selectedAxis;

        // 单轴定位：单选决定发绝对还是相对指令，位置和距离共用一个输入框
        [ObservableProperty]
        private bool _isAbsoluteMove = true;

        [ObservableProperty]
        private bool _isRelativeMove;

        [ObservableProperty]
        private string _moveValueLabel = "目标位置";

        [ObservableProperty]
        private string _moveValueText = "100";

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

        // 状态参数面板：所选轴的实时值，由 200 ms 定时刷新写入
        [ObservableProperty]
        private string _cmdPosText = "—";

        [ObservableProperty]
        private string _fbkPosText = "—";

        [ObservableProperty]
        private string _idleText = "—";

        [ObservableProperty]
        private string _axisStatusText = "—";

        [ObservableProperty]
        private string _cmdSpeedText = "—";

        [ObservableProperty]
        private string _fbkSpeedText = "—";

        [ObservableProperty]
        private string _moveTypeText = "—";

        // 轴参数：由「读取设置」填入，写入要到下一批
        [ObservableProperty]
        private string _atypeText = "";

        [ObservableProperty]
        private string _pulseModeText = "";

        [ObservableProperty]
        private string _unitsText = "";

        [ObservableProperty]
        private string _srampText = "";

        [ObservableProperty]
        private string _fastDecText = "";

        [ObservableProperty]
        private string _fwdInText = "";

        [ObservableProperty]
        private string _revInText = "";

        [ObservableProperty]
        private string _almInText = "";

        [ObservableProperty]
        private string _ioText = "";

        // 点动：按下写 SPEED 后发 VMOVE，松开发 CANCEL，所以由页面事件直接调方法
        [ObservableProperty]
        private string _jogSpeedText = "10";

        private bool _isJogging;

        // 传送带连续运行：仿真联调时让轴 3 一直走，Unity 那边的皮带才有速度
        [ObservableProperty]
        private string _conveyorSpeedText = "200";

        [ObservableProperty]
        private string _conveyorButtonText = "启动连续运行";

        [ObservableProperty]
        private string _conveyorText = "";

        private bool _isConveyorRunning;

        private CancellationTokenSource? _conveyorToken;

        [ObservableProperty]
        private string _homeSpeedText = "300";

        [ObservableProperty]
        private string _homeCreepText = "7";

        [ObservableProperty]
        private string _homeModeText = "3";

        [ObservableProperty]
        private string _homeDatumInText = "-1";

        [ObservableProperty]
        private string _homeFwdInText = "-1";

        [ObservableProperty]
        private string _homeRevInText = "1";

        // ZMC 控制器输入 OFF 视为有信号，常开传感器要反转成 ON 有效
        [ObservableProperty]
        private bool _isInputActiveOn;

        [ObservableProperty]
        private bool _isInputActiveOff = true;

        [ObservableProperty]
        private string _homeText = "";

        // 往复运动：在两个绝对位置之间来回，整串指令一次放进运动缓冲
        [ObservableProperty]
        private string _reciprocatePosAText = "0";

        [ObservableProperty]
        private string _reciprocatePosBText = "100";

        [ObservableProperty]
        private string _reciprocateDelayText = "500";

        [ObservableProperty]
        private string _reciprocateCountText = "8";

        [ObservableProperty]
        private string _reciprocateText = "";

        // 同步运动（电子齿轮）：从轴跟随主轴
        [ObservableProperty]
        private string _syncFollowAxisText = "0";

        [ObservableProperty]
        private string _syncDrivingAxisText = "1";

        [ObservableProperty]
        private string _syncRatioText = "1";

        [ObservableProperty]
        private string _syncText = "";

        [ObservableProperty]
        private bool _isRelativeInterp;

        [ObservableProperty]
        private bool _isAbsoluteInterp = true;

        [ObservableProperty]
        private int _circAxisX;

        [ObservableProperty]
        private int _circAxisY = 1;

        [ObservableProperty]
        private string _circCenterXText = "0";

        [ObservableProperty]
        private string _circCenterYText = "0";

        [ObservableProperty]
        private string _circEndXText = "0";

        [ObservableProperty]
        private string _circEndYText = "0";

        [ObservableProperty]
        private bool _isCircClockwise;

        [ObservableProperty]
        private bool _isCircCounterClockwise = true;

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
            EmergencyStopCommand.NotifyCanExecuteChanged();
            PauseCommand.NotifyCanExecuteChanged();
            ResumeCommand.NotifyCanExecuteChanged();
            EnableAxisCommand.NotifyCanExecuteChanged();
            DisableAxisCommand.NotifyCanExecuteChanged();
            ReadParamsCommand.NotifyCanExecuteChanged();
            WriteParamsCommand.NotifyCanExecuteChanged();
            LineInterpCommand.NotifyCanExecuteChanged();
            ArcInterpCommand.NotifyCanExecuteChanged();
            CircInterpCommand.NotifyCanExecuteChanged();
            StopInterpCommand.NotifyCanExecuteChanged();
            ClearInterpPositionCommand.NotifyCanExecuteChanged();
            HomeCommand.NotifyCanExecuteChanged();
            HomeStopCommand.NotifyCanExecuteChanged();
            ClearPositionCommand.NotifyCanExecuteChanged();
            ClearAlarmCommand.NotifyCanExecuteChanged();
            StartReciprocateCommand.NotifyCanExecuteChanged();
            StopReciprocateCommand.NotifyCanExecuteChanged();
            StartSyncCommand.NotifyCanExecuteChanged();
            StopSyncCommand.NotifyCanExecuteChanged();
            ToggleConveyorRunCommand.NotifyCanExecuteChanged();
            SetOutputCommand.NotifyCanExecuteChanged();
        }

        // 四组单选各用两个布尔属性表示，靠这里保持互斥，省掉一个反向转换器
        partial void OnIsInputActiveOnChanged(bool value)
        {
            if (value) IsInputActiveOff = false;
        }

        partial void OnIsInputActiveOffChanged(bool value)
        {
            if (value) IsInputActiveOn = false;
        }

        partial void OnIsRelativeInterpChanged(bool value)
        {
            if (value) IsAbsoluteInterp = false;
        }

        partial void OnIsAbsoluteInterpChanged(bool value)
        {
            if (value) IsRelativeInterp = false;
        }

        partial void OnIsCircClockwiseChanged(bool value)
        {
            if (value) IsCircCounterClockwise = false;
        }

        partial void OnIsCircCounterClockwiseChanged(bool value)
        {
            if (value) IsCircClockwise = false;
        }

        // 定位模式还要换输入框的标签，所以置 false 的那一次直接返回，标签由置 true 的那边写
        partial void OnIsAbsoluteMoveChanged(bool value)
        {
            if (!value) return;

            IsRelativeMove = false;
            MoveValueLabel = "目标位置";
        }

        partial void OnIsRelativeMoveChanged(bool value)
        {
            if (!value) return;

            IsAbsoluteMove = false;
            MoveValueLabel = "运动距离";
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

            // 断开前停止所有轴，避免连续运动在控制器端继续运行。
            MotionService.StopAxes(MotionService.Axes.Select(axis => axis.Axis).ToArray());

            int error = MotionService.Disconnect();
            IsConnected = MotionService.IsConnected;
            ConnectText = $"已断开（返回值 {error}）";
            MoveText = "";
            ActionText = "";
            ParamText = "";
            InterpText = "";
            HomeText = "";
            ReciprocateText = "";
            SyncText = "";
            ConveyorText = "";
            _isJogging = false;
            ResetConveyorRun();
            ShowUnavailable("未连接");
        }

        // 单轴定位：单选决定发绝对还是相对指令，速度写所选轴的 SPEED
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void Move()
        {
            bool relative = IsRelativeMove;
            if (!float.TryParse(MoveValueText, out float value) || !float.IsFinite(value) ||
                !float.TryParse(SpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                MoveText = relative
                    ? "请输入有效的相对距离（可正可负），速度必须大于 0"
                    : "请输入有效的目标位置，速度必须大于 0";
                return;
            }

            int error = MotionService.SetSpeed(SelectedAxis, speed);
            if (error != 0)
            {
                MoveText = $"设置速度失败，错误码 {error}";
                return;
            }

            error = relative
                ? MotionService.MoveRel(SelectedAxis, value)
                : MotionService.MoveAbs(new[] { SelectedAxis }, new[] { value });
            MoveText = error == 0
                ? $"已下发{(relative ? "相对" : "绝对")}移动：轴 {SelectedAxis} {(relative ? "移动" : "→")} {value}，右侧实时显示运动过程"
                : $"{(relative ? "相对" : "绝对")}移动失败，错误码 {error}";
        }

        // 往复：整串指令一次性放进运动缓冲，轴连续执行，中途不再经过上位机
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void StartReciprocate()
        {
            if (!float.TryParse(ReciprocatePosAText, out float posA) || !float.IsFinite(posA) ||
                !float.TryParse(ReciprocatePosBText, out float posB) || !float.IsFinite(posB) ||
                !int.TryParse(ReciprocateDelayText, out int delay) || delay < 0 ||
                !int.TryParse(ReciprocateCountText, out int count) || count < 1 || count > MaxReciprocateCount ||
                !float.TryParse(SpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                ReciprocateText = $"请输入两个有效位置、到位延时（不小于 0 毫秒）、往返次数（1~{MaxReciprocateCount}）和大于 0 的运动速度";
                return;
            }

            int axis = SelectedAxis;
            if (!MotionService.IsIdle(axis))
            {
                ReciprocateText = $"轴 {axis} 还在运动或缓冲里还有指令，先点「停止」等它停下来";
                return;
            }

            int error = MotionService.SetSpeed(axis, speed);
            if (error != 0)
            {
                ReciprocateText = $"设置速度失败，错误码 {error}";
                return;
            }

            for (int i = 0; i < count; i++)
            {
                error = MotionService.MoveAbs(new[] { axis }, new[] { posA });
                if (error == 0) error = MotionService.MoveDelay(axis, delay);
                if (error == 0) error = MotionService.MoveAbs(new[] { axis }, new[] { posB });
                if (error == 0) error = MotionService.MoveDelay(axis, delay);

                if (error != 0)
                {
                    ReciprocateText = $"第 {i + 1} 次往返下发失败，错误码 {error}；前 {i} 次已经在缓冲里，点「停止」清掉";
                    return;
                }
            }

            ReciprocateText = $"已下发 {count} 次往返：轴 {axis} 在 {posA} 和 {posB} 之间来回，每次到位停 {delay} ms，速度 {speed}；点「停止」清空缓冲";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void StopReciprocate()
        {
            int error = MotionService.StopAxis(SelectedAxis);
            ReciprocateText = error == 0
                ? $"轴 {SelectedAxis} 已停止，运动缓冲已清空"
                : $"停止失败，错误码 {error}";
        }

        // 同步（电子齿轮）：从轴的目标位置跟随主轴的测量位置，倍率是脉冲个数比例
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void StartSync()
        {
            if (!TryParseAxis(SyncDrivingAxisText, out int driving) || !TryParseAxis(SyncFollowAxisText, out int follow))
            {
                SyncText = $"主轴号和从轴号要在 0~{MotionService.Axes.Count - 1} 之间";
                return;
            }

            if (driving == follow)
            {
                SyncText = "主轴和从轴不能是同一个轴";
                return;
            }

            if (!float.TryParse(SyncRatioText, out float ratio) || !float.IsFinite(ratio) || ratio == 0)
            {
                SyncText = "同步倍率必须是不为 0 的数（可正可负）";
                return;
            }

            if (!MotionService.IsIdle(follow))
            {
                SyncText = $"从轴 {follow} 还在运动，先让它停下来";
                return;
            }

            int error = MotionService.Connect(ratio, driving, follow);
            SyncText = error == 0
                ? $"从轴 {follow} 已按倍率 {ratio} 跟随主轴 {driving}：主轴动，从轴跟着动。取消要点「取消同步」"
                : $"建立同步失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void StopSync()
        {
            if (!TryParseAxis(SyncFollowAxisText, out int follow))
            {
                SyncText = $"从轴号要在 0~{MotionService.Axes.Count - 1} 之间";
                return;
            }

            int error = MotionService.StopAxis(follow);
            SyncText = error == 0
                ? $"已对从轴 {follow} 发 CANCEL，同步连接已取消"
                : $"取消同步失败，错误码 {error}";
        }

        private static bool TryParseAxis(string text, out int axis)
        {
            return int.TryParse(text, out axis) && axis >= 0 && axis < MotionService.Axes.Count;
        }

        // 急停对所有轴生效，所以不跟所选轴走
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void EmergencyStop()
        {
            int error = MotionService.RapidStop();
            ResetConveyorRun();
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

        // 点动要按住才动、松开就停，一对命令表达不了按下和松开，所以由页面事件直接调
        public void JogStart(int direction)
        {
            if (!MotionService.IsConnected) return;

            // 轴 3 被点动接管后，连续运行就不成立了，开关状态跟着复位
            if (SelectedAxis == MotionService.AxisConveyor && _isConveyorRunning) ResetConveyorRun();

            if (!float.TryParse(JogSpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                MoveText = "点动速度必须是大于 0 的数";
                return;
            }

            int error = MotionService.SetSpeed(SelectedAxis, speed);
            if (error != 0)
            {
                MoveText = $"设置点动速度失败，错误码 {error}";
                return;
            }

            error = MotionService.StartJog(SelectedAxis, direction);
            _isJogging = error == 0;
            MoveText = error == 0
                ? $"轴 {SelectedAxis} 正在{(direction > 0 ? "正向" : "负向")}点动，速度 {speed}，松开按钮即停"
                : $"点动失败，错误码 {error}";
        }

        public void JogStop()
        {
            if (!_isJogging) return;
            _isJogging = false;

            if (!MotionService.IsConnected) return;

            int error = MotionService.StopAxis(SelectedAxis);
            MoveText = error == 0 ? $"轴 {SelectedAxis} 点动已停止" : $"停止点动失败，错误码 {error}";
        }

        // 传送带轴发一次 VMOVE 就一直走，再点一次发 CANCEL 停；切页不会停它，
        // 这样可以开着它切到实时监控页看 Unity 的皮带
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ToggleConveyorRun()
        {
            if (_isConveyorRunning)
            {
                int stopError = MotionService.StopAxis(MotionService.AxisConveyor);
                if (stopError != 0)
                {
                    ConveyorText = $"停止传送带失败，错误码 {stopError}";
                    return;
                }

                ResetConveyorRun();
                ConveyorText = "传送带已停止";
                return;
            }

            if (!float.TryParse(ConveyorSpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                ConveyorText = "传送带速度必须是大于 0 的数";
                return;
            }

            int error = MotionService.SetSpeed(MotionService.AxisConveyor, speed);
            if (error != 0)
            {
                ConveyorText = $"设置传送带速度失败，错误码 {error}";
                return;
            }

            error = MotionService.StartJog(MotionService.AxisConveyor, 1);
            if (error != 0)
            {
                ConveyorText = $"启动传送带失败，错误码 {error}";
                return;
            }

            _isConveyorRunning = true;
            ConveyorButtonText = "停止连续运行";
            ConveyorText = $"传送带（轴 3）正在连续运行，速度 {speed}，位置超过 {ConveyorWrapPosition} 自动清零";

            _conveyorToken = new CancellationTokenSource();
            _ = Task.Run(() => WrapConveyorPositionAsync(_conveyorToken.Token));
        }

        private void ResetConveyorRun()
        {
            _isConveyorRunning = false;
            ConveyorButtonText = "启动连续运行";
            _conveyorToken?.Cancel();
            _conveyorToken = null;
        }

        // 连续运行期间看着轴 3 的指令位置，过软限位就写回 0；只改坐标偏移，电机不停。
        // 放在后台任务里跑，切到别的页面时也继续看着
        private static async Task WrapConveyorPositionAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(100, token);

                    if (MotionService.GetAxisPos(MotionService.AxisConveyor, out float position) == 0 &&
                        position >= ConveyorWrapPosition)
                    {
                        MotionService.SetDpos(MotionService.AxisConveyor, 0);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        // 回零前把这一组参数写进控制器，任何一步失败就停在那一步
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void Home()
        {
            if (!float.TryParse(HomeSpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0 ||
                !float.TryParse(HomeCreepText, out float creep) || !float.IsFinite(creep) || creep <= 0 ||
                !int.TryParse(HomeModeText, out int mode) ||
                !int.TryParse(HomeDatumInText, out int datumIn) ||
                !int.TryParse(HomeFwdInText, out int fwdIn) ||
                !int.TryParse(HomeRevInText, out int revIn))
            {
                HomeText = "回零高速和爬行速度必须大于 0，回零模式与三个输入口编号必须是整数";
                return;
            }

            int axis = SelectedAxis;

            int error = MotionService.SetSpeed(axis, speed);
            if (error != 0)
            {
                HomeText = $"写入回零高速失败，错误码 {error}";
                return;
            }

            error = MotionService.SetCreep(axis, creep);
            if (error != 0)
            {
                HomeText = $"写入爬行速度失败，错误码 {error}";
                return;
            }

            error = MotionService.SetDatumIn(axis, datumIn);
            if (error != 0)
            {
                HomeText = $"写入原点输入口失败，错误码 {error}";
                return;
            }

            error = MotionService.SetFwdIn(axis, fwdIn);
            if (error != 0)
            {
                HomeText = $"写入正限位输入口失败，错误码 {error}";
                return;
            }

            error = MotionService.SetRevIn(axis, revIn);
            if (error != 0)
            {
                HomeText = $"写入负限位输入口失败，错误码 {error}";
                return;
            }

            // INVERT_IN 按输入口生效，-1 表示没接那一路，不写
            foreach (int input in new[] { datumIn, fwdIn, revIn }.Distinct())
            {
                if (input < 0) continue;

                error = MotionService.SetInvertIn(input, IsInputActiveOn);
                if (error != 0)
                {
                    HomeText = $"反转输入口 IN{input} 失败，错误码 {error}";
                    return;
                }
            }

            error = MotionService.Home(axis, mode);
            HomeText = error == 0
                ? $"轴 {axis} 已下发回零：模式 {mode}，高速 {speed}，爬行 {creep}。模式 1~6 找到原点后 DPOS 会自动归零"
                : $"回零失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void HomeStop()
        {
            int error = MotionService.StopAxis(SelectedAxis);
            HomeText = error == 0 ? $"轴 {SelectedAxis} 回零已停止" : $"停止回零失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ClearPosition()
        {
            int error = MotionService.SetDpos(SelectedAxis, 0);
            HomeText = error == 0
                ? $"轴 {SelectedAxis} 的指令坐标已清零（只改坐标偏移，电机不动，反馈位置 MPOS 不变）"
                : $"坐标清零失败，错误码 {error}";
        }

        // 手册：DATUM(0) 清除指定轴的错误状态
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ClearAlarm()
        {
            int error = MotionService.Home(SelectedAxis, 0);
            HomeText = error == 0 ? $"轴 {SelectedAxis} 的错误状态已清除" : $"报警清除失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ReadParams()
        {
            int error = MotionService.GetAxisParams(SelectedAxis, out AxisParams parameters);
            if (error != 0)
            {
                ParamText = $"读取轴 {SelectedAxis} 参数失败，错误码 {error}";
                return;
            }

            AtypeText = parameters.Atype.ToString();
            PulseModeText = parameters.PulseMode.ToString();
            UnitsText = parameters.Units.ToString();
            SpeedText = parameters.Speed.ToString("F2");
            AccelText = parameters.Accel.ToString("F2");
            DecelText = parameters.Decel.ToString("F2");
            SrampText = parameters.Sramp.ToString("F2");
            FastDecText = parameters.FastDec.ToString("F2");
            FwdInText = parameters.FwdIn.ToString();
            RevInText = parameters.RevIn.ToString();
            AlmInText = parameters.AlmIn.ToString();

            ParamText = $"轴 {SelectedAxis} 的 11 项参数已读出并填进输入框；改完点「写入设置」，会先弹确认框列出原值和新值";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void WriteParams()
        {
            if (!TryParseParams(out AxisParams target, out string errorText))
            {
                ParamText = errorText;
                return;
            }

            int axis = SelectedAxis;

            int error = MotionService.GetAxisParams(axis, out AxisParams current);
            if (error != 0)
            {
                ParamText = $"读取控制器当前参数失败，错误码 {error}，没有写入任何一项";
                return;
            }

            if (ConfirmWrite is not null && !ConfirmWrite(BuildWriteSummary(axis, current, target)))
            {
                ParamText = $"已取消，轴 {axis} 的参数没有改动";
                return;
            }

            bool TryWrite(string name, Func<int> write)
            {
                int code = write();
                if (code == 0) return true;

                ParamText = $"写入{name}失败，错误码 {code}；排在它前面的项已经写进控制器，没有回滚";
                return false;
            }

            // 轴类型最先写：换类型可能把其它项冲回默认值，后写的才能盖住
            if (!TryWrite("轴类型", () => MotionService.SetAtype(axis, target.Atype))) return;
            if (!TryWrite("脉冲模式", () => MotionService.SetPulseMode(axis, target.PulseMode))) return;
            if (!TryWrite("脉冲当量", () => MotionService.SetUnits(axis, target.Units))) return;
            if (!TryWrite("速度", () => MotionService.SetSpeed(axis, target.Speed))) return;
            if (!TryWrite("加速度", () => MotionService.SetAccel(axis, target.Accel))) return;
            if (!TryWrite("减速度", () => MotionService.SetDecel(axis, target.Decel))) return;
            if (!TryWrite("S 曲线时间", () => MotionService.SetSramp(axis, target.Sramp))) return;
            if (!TryWrite("快减速减速度", () => MotionService.SetFastDec(axis, target.FastDec))) return;
            if (!TryWrite("正硬限位", () => MotionService.SetFwdIn(axis, target.FwdIn))) return;
            if (!TryWrite("负硬限位", () => MotionService.SetRevIn(axis, target.RevIn))) return;
            if (!TryWrite("告警", () => MotionService.SetAlmIn(axis, target.AlmIn))) return;

            ParamText = $"轴 {axis} 的 11 项参数已写入控制器；点「读取设置」可以核对";
        }

        // 确认框由页面提供，视图模型只负责给出要确认的内容
        public Func<string, bool>? ConfirmWrite { get; set; }

        private bool TryParseParams(out AxisParams target, out string errorText)
        {
            target = new AxisParams();
            errorText = "";

            if (!int.TryParse(AtypeText, out int atype))
            {
                errorText = "轴类型必须是整数";
                return false;
            }

            if (!int.TryParse(PulseModeText, out int pulseMode) || pulseMode < 0 || pulseMode > 7)
            {
                errorText = "脉冲模式必须是 0~7 的整数（0-3 脉冲+方向，4-7 双脉冲）";
                return false;
            }

            if (!TryParseFloat(UnitsText, out float units) || units <= 0)
            {
                errorText = "脉冲当量必须大于 0";
                return false;
            }

            if (!TryParseFloat(SpeedText, out float speed) || speed <= 0)
            {
                errorText = "速度必须大于 0";
                return false;
            }

            if (!TryParseFloat(AccelText, out float accel) || accel <= 0)
            {
                errorText = "加速度必须大于 0";
                return false;
            }

            if (!TryParseFloat(DecelText, out float decel) || decel <= 0)
            {
                errorText = "减速度必须大于 0";
                return false;
            }

            if (!TryParseFloat(SrampText, out float sramp) || sramp < 0)
            {
                errorText = "S 曲线时间不能为负（0 是梯形加减速）";
                return false;
            }

            if (!TryParseFloat(FastDecText, out float fastDec) || fastDec < 0)
            {
                errorText = "快减速减速度不能为负";
                return false;
            }

            if (!TryParseInput(FwdInText, out int fwdIn) ||
                !TryParseInput(RevInText, out int revIn) ||
                !TryParseInput(AlmInText, out int almIn))
            {
                errorText = "正硬限位、负硬限位、告警的输入口编号必须是整数，-1 表示不接";
                return false;
            }

            target = new AxisParams
            {
                Atype = atype,
                PulseMode = pulseMode,
                Units = units,
                Speed = speed,
                Accel = accel,
                Decel = decel,
                Sramp = sramp,
                FastDec = fastDec,
                FwdIn = fwdIn,
                RevIn = revIn,
                AlmIn = almIn
            };
            return true;
        }

        private static string BuildWriteSummary(int axis, AxisParams current, AxisParams target)
        {
            var lines = new List<string>
            {
                $"轴 {axis} 的参数即将写入控制器，确认后立即生效：",
                "",
                $"  轴类型：{current.Atype} → {target.Atype}",
                $"  脉冲模式：{current.PulseMode} → {target.PulseMode}",
                $"  脉冲当量：{current.Units} → {target.Units}",
                $"  速度：{current.Speed} → {target.Speed}",
                $"  加速度：{current.Accel} → {target.Accel}",
                $"  减速度：{current.Decel} → {target.Decel}",
                $"  S 曲线时间：{current.Sramp} → {target.Sramp}",
                $"  快减速减速度：{current.FastDec} → {target.FastDec}",
                $"  正硬限位：{current.FwdIn} → {target.FwdIn}",
                $"  负硬限位：{current.RevIn} → {target.RevIn}",
                $"  告警：{current.AlmIn} → {target.AlmIn}",
                "",
                "轴类型和脉冲当量写错会让轴不动或走错距离。"
            };

            return string.Join(Environment.NewLine, lines);
        }

        private static bool TryParseFloat(string text, out float value) =>
            float.TryParse(text, out value) && float.IsFinite(value);

        private static bool TryParseInput(string text, out int value) =>
            int.TryParse(text, out value) && value >= -1;

        [RelayCommand]
        private void PreviousAxis()
        {
            int count = MotionService.Axes.Count;
            SelectedAxis = (SelectedAxis - 1 + count) % count;
        }

        [RelayCommand]
        private void NextAxis()
        {
            SelectedAxis = (SelectedAxis + 1) % MotionService.Axes.Count;
        }

        // 勾选框已经把 IsOn 改成用户想要的状态，这里只负责把这一路写回控制器
        [RelayCommand(CanExecute = nameof(CanSetOutput))]
        private void SetOutput(int index)
        {
            bool on = OutputPoints[index].IsOn;
            int error = MotionService.SetOutput(index, on);
            IoText = error == 0
                ? $"OUT{index} 已置为 {(on ? "开" : "关")}"
                : $"写入 OUT{index} 失败，错误码 {error}";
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

            error = IsRelativeInterp
                ? MotionService.MoveRel(axes.ToArray(), positions.ToArray())
                : MotionService.MoveAbs(axes.ToArray(), positions.ToArray());
            InterpText = error == 0
                ? $"已下发{(IsRelativeInterp ? "相对" : "绝对")}直线插补：轴 {string.Join("、", axes)} {(IsRelativeInterp ? "各移动" : "→")} {string.Join("、", positions)}，主轴 {axes[0]} 速度 {speed}"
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

        // 停止和清零只用到轴列表，不用解析位置
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void StopInterp()
        {
            if (!TryGetInterpAxes(out int[] axes))
            {
                InterpText = "请先勾选要停止的轴";
                return;
            }

            int error = MotionService.StopAxes(axes);
            InterpText = error == 0
                ? $"已停止轴 {string.Join("、", axes)}：取消当前运动和缓冲运动，插补组一并停下"
                : $"停止失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void ClearInterpPosition()
        {
            if (!TryGetInterpAxes(out int[] axes))
            {
                InterpText = "请先勾选要清零的轴";
                return;
            }

            foreach (int axis in axes)
            {
                int error = MotionService.SetDpos(axis, 0);
                if (error != 0)
                {
                    InterpText = $"轴 {axis} 坐标清零失败，错误码 {error}";
                    return;
                }
            }

            InterpText = $"轴 {string.Join("、", axes)} 的指令坐标已清零（只改坐标偏移，电机不动）";
        }

        // 圆心画弧：手册规定只用轴列表前两个轴，起点是当前位置，不支持整圆
        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void CircInterp()
        {
            if (CircAxisX == CircAxisY)
            {
                InterpText = "圆心画弧的两个轴不能选同一个";
                return;
            }

            if (!float.TryParse(CircCenterXText, out float centerX) || !float.IsFinite(centerX) ||
                !float.TryParse(CircCenterYText, out float centerY) || !float.IsFinite(centerY) ||
                !float.TryParse(CircEndXText, out float endX) || !float.IsFinite(endX) ||
                !float.TryParse(CircEndYText, out float endY) || !float.IsFinite(endY))
            {
                InterpText = "圆心和终点必须都是有效数字";
                return;
            }

            if (!float.TryParse(InterpSpeedText, out float speed) || !float.IsFinite(speed) || speed <= 0)
            {
                InterpText = "插补速度必须是大于 0 的数";
                return;
            }

            int error = MotionService.SetSpeed(CircAxisX, speed);
            if (error != 0)
            {
                InterpText = $"设置主轴速度失败，错误码 {error}";
                return;
            }

            error = MotionService.MoveCircAbs(
                new[] { CircAxisX, CircAxisY }, endX, endY, centerX, centerY, IsCircClockwise ? 1 : 0);
            InterpText = error == 0
                ? $"已下发圆心画弧：轴 {CircAxisX}、{CircAxisY}，圆心 ({centerX}, {centerY})，终点 ({endX}, {endY})，{(IsCircClockwise ? "顺时针" : "逆时针")}；起点是当前位置，走不了整圆"
                : $"圆心画弧失败，错误码 {error}";
        }

        private bool TryGetInterpAxes(out int[] axes)
        {
            var list = new List<int>();
            if (UseX) list.Add(MotionService.AxisX);
            if (UseY) list.Add(MotionService.AxisY);
            if (UseZ) list.Add(MotionService.AxisZ);

            axes = list.ToArray();
            return axes.Length > 0;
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
        private bool CanSetOutput(int index) => MotionService.IsConnected;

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
            ShowStatusUnavailable();

            foreach (var point in InputPoints)
            {
                point.Value = "—";
            }

            foreach (var point in OutputPoints)
            {
                point.IsOn = false;
            }
        }

        private void ShowStatusUnavailable()
        {
            CmdPosText = "—";
            FbkPosText = "—";
            IdleText = "—";
            AxisStatusText = "—";
            CmdSpeedText = "—";
            FbkSpeedText = "—";
            MoveTypeText = "—";
        }

        // 状态参数面板：只读所选轴，和右侧四轴表格互不影响
        private void RefreshSelectedAxis()
        {
            int axis = SelectedAxis;

            if (MotionService.GetAxisState(axis, out float dpos, out bool isIdle, out int status) != 0 ||
                MotionService.GetMpos(axis, out float mpos) != 0 ||
                MotionService.GetVpSpeed(axis, out float vpSpeed) != 0 ||
                MotionService.GetMspeed(axis, out float mSpeed) != 0 ||
                MotionService.GetMtype(axis, out int moveType) != 0)
            {
                ShowStatusUnavailable();
                return;
            }

            CmdPosText = dpos.ToString("F3");
            FbkPosText = mpos.ToString("F3");
            IdleText = isIdle ? "-1（停止）" : "0（运动中）";
            AxisStatusText = $"0x{status:X8}";
            CmdSpeedText = vpSpeed.ToString("F3");
            FbkSpeedText = mSpeed.ToString("F3");
            MoveTypeText = moveType.ToString();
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

            RefreshSelectedAxis();
            RefreshIo();

            MonitorText = $"最近刷新：{DateTime.Now:HH:mm:ss.fff}";
        }
    }
}
