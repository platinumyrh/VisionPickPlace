using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using UnityBridge;

namespace MyWPFDemo.ViewModels
{
    // 自动九点标定：按固定矩形生成 3×3 目标点，逐点复用单点验证的
    // 吸嘴携带 → 移动读 MPOS → 放件移开吸嘴 → RequestId 拍照识别 → 返回吸起 闭环。
    // 只有九点全部成功且仿射残差不超过阈值时才更新 CalibrationState 并写 calibration.json。
    public partial class NinePointViewModel : ObservableObject
    {
        public const double BoundaryXMin = 108;
        public const double BoundaryXMax = 162;
        public const double BoundaryYMin = -650;
        public const double BoundaryYMax = -459;

        private const double BoundaryToleranceMm = 0.05;
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);
        // 轴到位后等一小段时间，让 9000 位置链路把最终 MPOS 和 Unity 场景位置同步完成
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);

        private readonly CalibrationState _calibration;
        private readonly UnitySimulationHost _unityHost;
        private readonly DispatcherTimer _timer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        private readonly List<CalibPoint> _collected = new();

        private CancellationTokenSource? _operationCts;
        private NinePointPointRow? _currentLoopRow;
        private string _currentStep = "准备";
        private string _workpieceState = "标定工件尚未生成/挂载";
        private string _priorReport = "";
        private double _recordedAxisX;
        private double _recordedAxisY;
        private bool _suppressSettingsSave;

        public string CalibrationBoundsText =>
            $"固定标定边界：X {BoundaryXMin:0.###} ~ {BoundaryXMax:0.###} mm，Y {BoundaryYMin:0.###} ~ {BoundaryYMax:0.###} mm";

        [ObservableProperty]
        private string _offsetXText = "0";

        [ObservableProperty]
        private string _offsetYText = "0";

        [ObservableProperty]
        private string _placeZText = "-67.8";

        [ObservableProperty]
        private string _liftZText = "0";

        [ObservableProperty]
        private string _parkXText = "0";

        [ObservableProperty]
        private string _parkYText = "0";

        [ObservableProperty]
        private string _speedText = "200";

        [ObservableProperty]
        private string _moveTimeoutText = "10";

        [ObservableProperty]
        private string _maxResidualText = "0.5";

        [ObservableProperty]
        private bool _isRunning;

        [ObservableProperty]
        private string _progressText = "进度：0/9";

        [ObservableProperty]
        private string _statusText = "未开始";

        [ObservableProperty]
        private string _errorText = "";

        [ObservableProperty]
        private string _currentPointText = "当前点：—";

        [ObservableProperty]
        private string _currentTargetText = "目标坐标：—";

        [ObservableProperty]
        private string _liveMposText = "实时 MPOS：X=—  Y=—";

        [ObservableProperty]
        private string _currentMposText = "实际 MPOS：—";

        [ObservableProperty]
        private string _currentRequestIdText = "拍照 RequestId：—";

        [ObservableProperty]
        private string _currentRecognitionText = "圆心识别：—";

        [ObservableProperty]
        private string _currentResidualText = "残差：—";

        [ObservableProperty]
        private string _imageLinkStatus = "图像链路：未监听";

        [ObservableProperty]
        private BitmapSource? _captureImage;

        [ObservableProperty]
        private string _resultText = "尚无抓拍图；运行前可先核对下方九个目标点是否都在标定边界内。";

        [ObservableProperty]
        private string _reportText = "";

        public ObservableCollection<NinePointPointRow> Points { get; } = new();

        public bool CanStart => !IsRunning;

        public bool CanCancel => IsRunning;

        public NinePointViewModel(CalibrationState calibration, UnitySimulationHost unityHost)
        {
            _calibration = calibration;
            _unityHost = unityHost;

            LoadSettings();
            ResetPointRows("待采集");
            ReportText = DescribeExistingCalibration();
            _timer.Tick += (_, _) => RefreshLiveMpos();

            _unityHost.ImageStatusChanged += message =>
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null) dispatcher.Invoke(() => ImageLinkStatus = message);
            };
        }

        public void Start()
        {
            RefreshLiveMpos();
            _timer.Start();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        private void LoadSettings()
        {
            NinePointParams saved = NinePointSettingsStore.Load();
            _suppressSettingsSave = true;
            try
            {
                OffsetXText = saved.OffsetX.ToString(CultureInfo.InvariantCulture);
                OffsetYText = saved.OffsetY.ToString(CultureInfo.InvariantCulture);
                PlaceZText = saved.PlaceZ.ToString(CultureInfo.InvariantCulture);
                LiftZText = saved.LiftZ.ToString(CultureInfo.InvariantCulture);
                ParkXText = saved.ParkX.ToString(CultureInfo.InvariantCulture);
                ParkYText = saved.ParkY.ToString(CultureInfo.InvariantCulture);
                SpeedText = saved.Speed.ToString(CultureInfo.InvariantCulture);
                MoveTimeoutText = saved.MoveTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
                MaxResidualText = saved.MaxResidualMm.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _suppressSettingsSave = false;
            }
        }

        private void SaveParametersIfValid()
        {
            if (_suppressSettingsSave) return;
            if (!TryReadSettings(out NinePointSettings settings, out _)) return;

            try
            {
                NinePointSettingsStore.Save(ToParams(settings));
            }
            catch (Exception)
            {
                // 输入框编辑过程中写文件失败不打断操作，启动时会再次保存并给出明确错误
            }
        }

        partial void OnOffsetXTextChanged(string value) => SaveParametersIfValid();
        partial void OnOffsetYTextChanged(string value) => SaveParametersIfValid();
        partial void OnPlaceZTextChanged(string value) => SaveParametersIfValid();
        partial void OnLiftZTextChanged(string value) => SaveParametersIfValid();
        partial void OnParkXTextChanged(string value) => SaveParametersIfValid();
        partial void OnParkYTextChanged(string value) => SaveParametersIfValid();
        partial void OnSpeedTextChanged(string value) => SaveParametersIfValid();
        partial void OnMoveTimeoutTextChanged(string value) => SaveParametersIfValid();
        partial void OnMaxResidualTextChanged(string value) => SaveParametersIfValid();

        private static NinePointParams ToParams(NinePointSettings settings) => new()
        {
            OffsetX = settings.OffsetX,
            OffsetY = settings.OffsetY,
            PlaceZ = settings.PlaceZ,
            LiftZ = settings.LiftZ,
            ParkX = settings.ParkX,
            ParkY = settings.ParkY,
            Speed = settings.Speed,
            MoveTimeoutSeconds = settings.MoveTimeoutSeconds,
            MaxResidualMm = settings.MaxResidualMm
        };

        partial void OnIsRunningChanged(bool value)
        {
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanCancel));
            StartCommand.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
        }

        private void RefreshLiveMpos()
        {
            if (!MotionService.IsConnected)
            {
                LiveMposText = "实时 MPOS：X=—  Y=—（控制器未连接）";
                return;
            }

            int errorX = MotionService.GetMpos(MotionService.AxisX, out float x);
            int errorY = MotionService.GetMpos(MotionService.AxisY, out float y);
            if (errorX != 0 || errorY != 0)
            {
                LiveMposText = $"实时 MPOS 读取失败：X 错误码 {errorX}，Y 错误码 {errorY}";
                return;
            }

            LiveMposText = $"实时 MPOS：X={x:F3} mm  Y={y:F3} mm";
        }

        private static List<(double X, double Y)> BuildTargetPoints()
        {
            double[] xs = { BoundaryXMin, (BoundaryXMin + BoundaryXMax) / 2.0, BoundaryXMax };
            double[] ys = { BoundaryYMin, (BoundaryYMin + BoundaryYMax) / 2.0, BoundaryYMax };
            var points = new List<(double X, double Y)>(9);
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 3; col++)
                {
                    points.Add((xs[col], ys[row]));
                }
            }
            return points;
        }

        private void ResetPointRows(string status)
        {
            Points.Clear();
            int index = 0;
            foreach (var target in BuildTargetPoints())
            {
                index++;
                Points.Add(new NinePointPointRow
                {
                    Index = index,
                    TargetX = target.X,
                    TargetY = target.Y,
                    Status = status
                });
            }
        }

        private bool TryReadSettings(out NinePointSettings settings, out string error)
        {
            settings = default!;
            if (!TryParseNumber(OffsetXText, "吸嘴偏移 X", out double offsetX, out error)
                || !TryParseNumber(OffsetYText, "吸嘴偏移 Y", out double offsetY, out error)
                || !TryParseNumber(PlaceZText, "Z 放件高度", out double placeZ, out error)
                || !TryParseNumber(LiftZText, "Z 抬升高度", out double liftZ, out error)
                || !TryParseNumber(ParkXText, "移出视野 X", out double parkX, out error)
                || !TryParseNumber(ParkYText, "移出视野 Y", out double parkY, out error)
                || !TryParseNumber(SpeedText, "速度", out double speed, out error)
                || !TryParseNumber(MoveTimeoutText, "到位超时", out double moveTimeout, out error)
                || !TryParseNumber(MaxResidualText, "最大允许残差", out double maxResidual, out error))
            {
                return false;
            }

            if (speed <= 0)
            {
                error = "参数「速度」必须大于 0";
                return false;
            }
            if (moveTimeout <= 0 || moveTimeout > 600)
            {
                error = "参数「到位超时」必须在 0~600 秒之间";
                return false;
            }
            if (liftZ <= placeZ)
            {
                error = "参数「Z 抬升高度」必须大于「Z 放件高度」（Z 正方向向上）";
                return false;
            }
            if (maxResidual <= 0)
            {
                error = "参数「最大允许残差」必须大于 0 mm";
                return false;
            }

            settings = new NinePointSettings(offsetX, offsetY, placeZ, liftZ, parkX, parkY, speed, moveTimeout, maxResidual);
            error = "";
            return true;
        }

        private static bool ValidatePlan(out string error)
        {
            if (!double.IsFinite(BoundaryXMin) || !double.IsFinite(BoundaryXMax)
                || !double.IsFinite(BoundaryYMin) || !double.IsFinite(BoundaryYMax)
                || BoundaryXMin >= BoundaryXMax || BoundaryYMin >= BoundaryYMax)
            {
                error = "标定边界配置无效：X/Y 上下限必须有效且下限小于上限";
                return false;
            }

            var targets = BuildTargetPoints();
            if (targets.Count != 9)
            {
                error = $"标定点数量错误：应为 9 个，实际 {targets.Count} 个";
                return false;
            }

            foreach (var target in targets)
            {
                if (!double.IsFinite(target.X) || !double.IsFinite(target.Y)
                    || target.X < BoundaryXMin - 1e-9 || target.X > BoundaryXMax + 1e-9
                    || target.Y < BoundaryYMin - 1e-9 || target.Y > BoundaryYMax + 1e-9)
                {
                    error = $"标定点 ({target.X:F3}, {target.Y:F3}) 超出标定边界";
                    return false;
                }
            }

            error = "";
            return true;
        }

        [RelayCommand(CanExecute = nameof(CanStart))]
        private async Task StartAsync()
        {
            if (IsRunning) return;

            if (!TryReadSettings(out NinePointSettings settings, out string paramError))
            {
                ErrorText = paramError;
                StatusText = "参数错误，未启动九点标定";
                return;
            }
            try
            {
                NinePointSettingsStore.Save(ToParams(settings));
            }
            catch (Exception saveError)
            {
                ErrorText = $"保存九点标定参数失败：{saveError.Message}";
                StatusText = "参数保存失败，未启动九点标定";
                return;
            }
            if (!ValidatePlan(out string planError))
            {
                ErrorText = planError;
                StatusText = "标定点校验失败，未启动";
                return;
            }
            if (!MotionService.IsConnected)
            {
                ErrorText = "控制器未连接，请先到「实时监控」页连接控制器";
                StatusText = "控制器未连接，未启动";
                return;
            }

            try
            {
                CalibrationMotion.ReadMposXyOrThrow();
            }
            catch (Exception e)
            {
                ErrorText = e.Message;
                StatusText = "启动前检查 MPOS 失败，未启动";
                return;
            }

            _collected.Clear();
            _priorReport = DescribeExistingCalibration();
            ResetPointRows("待采集");
            ProgressText = "进度：0/9";
            ErrorText = "";
            CurrentPointText = "当前点：—";
            CurrentTargetText = "目标坐标：—";
            CurrentMposText = "实际 MPOS：—";
            CurrentRequestIdText = "拍照 RequestId：—";
            CurrentRecognitionText = "圆心识别：—";
            CurrentResidualText = "残差：九点拟合后计算";
            _workpieceState = "标定工件尚未生成/挂载";

            var cts = BeginOperation();
            string? fitReportOnFailure = null;
            try
            {
                _currentStep = "开始标定：请求 Unity 生成并挂载标定工件";
                StatusText = "运行中：正在请求 Unity 在吸嘴挂载点生成/挂载标定工件…";
                ReportText = "九点自动标定运行中…\n旧标定矩阵尚未改动；只有九点全部成功且残差达标才会写入 calibration.json。\n\n" + _priorReport;

                var start = await _unityHost.StartCalibrationAsync(RequestTimeout, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                if (!start.Success)
                {
                    string state = start.AckReceived
                        ? "Unity 明确拒绝，工件状态保持原样"
                        : "请求未确认，请查看 Unity 面板确认工件状态";
                    throw new InvalidOperationException($"开始标定失败：{start.Error}；{state}");
                }
                CurrentRequestIdText = $"开始标定 RequestId：{start.RequestId}；当前点拍照 RequestId：—";
                _workpieceState = "标定工件已由 Unity 挂载在吸嘴";

                var targets = BuildTargetPoints();
                for (int i = 0; i < targets.Count; i++)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    CalibrationMotion.EnsureConnected();

                    var target = targets[i];
                    var row = Points[i];
                    _currentLoopRow = row;
                    int pointNo = i + 1;

                    CurrentPointText = $"当前点：{pointNo}/9";
                    CurrentTargetText =
                        $"目标圆心机械坐标：X={target.X:F3} mm  Y={target.Y:F3} mm；" +
                        $"轴目标（目标-偏移）：X={target.X - settings.OffsetX:F3} mm  Y={target.Y - settings.OffsetY:F3} mm";
                    CurrentMposText = "实际 MPOS：等待定位…";
                    CurrentRequestIdText = $"当前点拍照 RequestId：—";
                    CurrentRecognitionText = "圆心识别：等待采集";
                    CurrentResidualText = "残差：九点拟合后计算";
                    row.Status = "移动中";
                    ProgressText = $"进度：{i}/9（第 {pointNo} 点采集中）";

                    _currentStep = $"第 {pointNo} 点：Z 抬升到抬升高度";
                    StatusText = $"运行中：第 {pointNo}/9 点，{_currentStep}…";
                    await CalibrationMotion.MoveZAsync(
                        settings.LiftZ, settings.Speed, settings.MoveTimeoutSeconds, _currentStep, cts.Token);

                    _currentStep = $"第 {pointNo} 点：XY 移动到目标位置";
                    StatusText = $"运行中：第 {pointNo}/9 点，{_currentStep}…";
                    await CalibrationMotion.MoveXyAsync(
                        target.X - settings.OffsetX, target.Y - settings.OffsetY,
                        settings.Speed, settings.MoveTimeoutSeconds, _currentStep, cts.Token);
                    await Task.Delay(SettleDelay, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();

                    _currentStep = $"第 {pointNo} 点：读取 X/Y MPOS 并保存机械坐标";
                    StatusText = $"运行中：第 {pointNo}/9 点，{_currentStep}…";
                    var (mposX, mposY) = CalibrationMotion.ReadMposXyOrThrow();
                    double centerX = mposX + settings.OffsetX;
                    double centerY = mposY + settings.OffsetY;
                    if (!IsInsideBounds(centerX, centerY, BoundaryToleranceMm))
                    {
                        throw new InvalidOperationException(
                            $"第 {pointNo} 点实际圆心位置超出标定边界：X={centerX:F3}，Y={centerY:F3}");
                    }

                    _recordedAxisX = mposX;
                    _recordedAxisY = mposY;
                    row.AxisX = mposX;
                    row.AxisY = mposY;
                    row.MachineX = centerX;
                    row.MachineY = centerY;
                    row.Status = "已定位";
                    CurrentMposText =
                        $"实际 MPOS：X={mposX:F3} mm  Y={mposY:F3} mm；" +
                        $"圆心机械坐标（MPOS+偏移）：X={centerX:F3} mm  Y={centerY:F3} mm";

                    _currentStep = $"第 {pointNo} 点：Z 下降到放件高度并释放工件";
                    StatusText = $"运行中：第 {pointNo}/9 点，{_currentStep}…";
                    await CalibrationMotion.MoveZAsync(
                        settings.PlaceZ, settings.Speed, settings.MoveTimeoutSeconds, _currentStep, cts.Token);
                    await Task.Delay(SettleDelay, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();

                    var release = await _unityHost.ReleaseCalibrationWorkpieceAsync(RequestTimeout, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();
                    if (!release.Success)
                    {
                        _workpieceState = release.AckReceived
                            ? "标定工件仍在吸嘴（Unity 明确报告未释放）"
                            : "工件状态未确认（放件请求超时/断线，可能仍在吸嘴或已到传送带，请查看 Unity 面板）";
                        throw new InvalidOperationException($"第 {pointNo} 点放件失败：{release.Error}；{_workpieceState}");
                    }
                    _workpieceState = "标定工件在传送带上（静止）";
                    row.Status = "已放件";

                    _currentStep = $"第 {pointNo} 点：吸嘴抬起并移出工业相机视野";
                    StatusText = $"运行中：第 {pointNo}/9 点，{_currentStep}…";
                    await CalibrationMotion.MoveZAsync(
                        settings.LiftZ, settings.Speed, settings.MoveTimeoutSeconds, $"{_currentStep}（Z 抬升）", cts.Token);
                    await CalibrationMotion.MoveXyAsync(
                        settings.ParkX, settings.ParkY, settings.Speed, settings.MoveTimeoutSeconds,
                        $"{_currentStep}（XY 移出视野）", cts.Token);
                    await Task.Delay(SettleDelay, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();

                    _currentStep = $"第 {pointNo} 点：请求 Unity 拍照";
                    StatusText = $"运行中：第 {pointNo}/9 点，等待 Unity 返回同 RequestId 图像…";
                    var capture = await _unityHost.RequestCaptureAsync(RequestTimeout, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();

                    if (capture.RequestId != 0)
                    {
                        row.RequestId = capture.RequestId;
                        CurrentRequestIdText = $"当前点拍照 RequestId：{capture.RequestId}";
                    }
                    if (!capture.Success || capture.Frame == null)
                        throw new InvalidOperationException($"第 {pointNo} 点拍照失败：{capture.Error}；工件仍在传送带");

                    var frame = capture.Frame;
                    if (capture.RequestId == 0 || frame.RequestId != capture.RequestId)
                    {
                        throw new InvalidOperationException(
                            $"第 {pointNo} 点拍照响应 RequestId 不匹配：请求 {capture.RequestId}，响应 {frame.RequestId}");
                    }
                    row.RequestId = frame.RequestId;


                    _currentStep = $"第 {pointNo} 点：检查图像并识别圆心";
                    StatusText = $"运行中：第 {pointNo}/9 点，识别圆形工件…";
                    if (!CalibrationCapture.TryAnalyze(frame, out CalibrationCaptureResult? analyzed, out string frameError)
                        || analyzed == null)
                    {
                        throw new InvalidOperationException(
                            $"第 {pointNo} 点图像无效：{frameError}；工件仍在传送带");
                    }
                    CaptureImage = analyzed.DebugImage;
                    if (analyzed.Circle == null)
                    {
                        throw new InvalidOperationException(
                            $"第 {pointNo} 点未识别到圆形工件：{analyzed.VisionMessage}；工件仍在传送带");
                    }

                    var circle = analyzed.Circle;
                    var capturedAt = new DateTime(frame.CaptureTicks, DateTimeKind.Utc).ToLocalTime();
                    row.PixelX = circle.CenterX;
                    row.PixelY = circle.CenterY;
                    row.DiameterPx = circle.Diameter;
                    row.Circularity = circle.Circularity;
                    row.CapturedAt = capturedAt;
                    row.Status = "已采集，等待吸起";
                    CurrentRecognitionText =
                        $"圆心像素：({circle.CenterX:F1}, {circle.CenterY:F1}) px；" +
                        $"直径 {circle.Diameter:F1} px；圆度 {circle.Circularity:F3}";
                    ResultText = BuildPointResultText(
                        pointNo, target.X, target.Y, mposX, mposY, centerX, centerY, settings, frame, circle, capturedAt);

                    _collected.Add(new CalibPoint
                    {
                        Index = pointNo,
                        RequestId = frame.RequestId,
                        PixelX = circle.CenterX,
                        PixelY = circle.CenterY,
                        MachineX = centerX,
                        MachineY = centerY,
                        DiameterPx = circle.Diameter,
                        Circularity = circle.Circularity,
                        CapturedAt = capturedAt
                    });

                    _currentStep = $"第 {pointNo} 点：返回记录位置并重新吸起工件";
                    StatusText = $"运行中：第 {pointNo}/9 点，返回记录位置吸起工件…";
                    await CalibrationMotion.MoveXyAsync(
                        _recordedAxisX, _recordedAxisY, settings.Speed, settings.MoveTimeoutSeconds,
                        $"{_currentStep}（XY 返回）", cts.Token);
                    await CalibrationMotion.MoveZAsync(
                        settings.PlaceZ, settings.Speed, settings.MoveTimeoutSeconds,
                        $"{_currentStep}（Z 下降到放件高度）", cts.Token);
                    await Task.Delay(SettleDelay, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();

                    var pick = await _unityHost.PickCalibrationWorkpieceAsync(RequestTimeout, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();
                    if (!pick.Success)
                    {
                        _workpieceState = pick.AckReceived
                            ? "标定工件仍在传送带上（Unity 明确报告未吸起）"
                            : "工件状态未确认（吸起请求超时/断线，可能仍在传送带或已挂回吸嘴，请查看 Unity 面板）";
                        throw new InvalidOperationException($"第 {pointNo} 点吸起失败：{pick.Error}；{_workpieceState}");
                    }
                    _workpieceState = "标定工件已重新吸起并挂在吸嘴";
                    row.Status = "已吸起";

                    await CalibrationMotion.MoveZAsync(
                        settings.LiftZ, settings.Speed, settings.MoveTimeoutSeconds,
                        $"{_currentStep}（Z 抬升）", cts.Token);
                    row.Status = "已完成（已吸起）";
                    _currentLoopRow = null;
                    ProgressText = $"进度：{pointNo}/9";
                }

                _currentStep = "九点拟合与残差校验";
                StatusText = "9 点采集完成，正在拟合仿射矩阵并校验残差…";

                if (_collected.Count != 9)
                    throw new InvalidOperationException($"九点拟合失败：数据不足，当前 {_collected.Count} 个点");
                if (!CalibrationService.TrySolveAffine(_collected, out AffineTransform? transform, out string fitError)
                    || transform == null)
                {
                    throw new InvalidOperationException($"九点拟合失败：{fitError}");
                }

                double totalResidual = 0;
                double maxResidual = 0;
                int maxPointIndex = 0;
                foreach (var point in _collected)
                {
                    double residual = CalibrationService.ComputeResidualMm(transform, point);
                    point.ResidualMm = residual;
                    if (point.Index >= 1 && point.Index <= Points.Count)
                        Points[point.Index - 1].ResidualMm = residual;
                    totalResidual += residual;
                    if (residual > maxResidual)
                    {
                        maxResidual = residual;
                        maxPointIndex = point.Index;
                    }
                }
                double averageResidual = totalResidual / _collected.Count;
                CurrentResidualText =
                    $"平均残差：{averageResidual:F3} mm；最大残差：{maxResidual:F3} mm（第 {maxPointIndex} 点）；" +
                    $"允许阈值：{settings.MaxResidualMm:F3} mm";

                if (maxResidual > settings.MaxResidualMm)
                {
                    string reason =
                        $"最大残差 {maxResidual:F3} mm 超过允许阈值 {settings.MaxResidualMm:F3} mm（第 {maxPointIndex} 点）";
                    fitReportOnFailure = BuildFitReport(
                        transform, averageResidual, maxResidual, maxPointIndex, settings.MaxResidualMm, false, reason);
                    throw new InvalidOperationException($"九点拟合校验失败：{reason}；未保存、未覆盖旧标定矩阵");
                }

                var oldTransform = _calibration.Transform;
                double oldCenterX = _calibration.GridCenterX;
                double oldCenterY = _calibration.GridCenterY;
                double oldStep = _calibration.GridStep;
                double oldXMin = _calibration.GridXMin;
                double oldXMax = _calibration.GridXMax;
                double oldYMin = _calibration.GridYMin;
                double oldYMax = _calibration.GridYMax;

                _calibration.Transform = transform;
                _calibration.GridCenterX = (BoundaryXMin + BoundaryXMax) / 2.0;
                _calibration.GridCenterY = (BoundaryYMin + BoundaryYMax) / 2.0;
                _calibration.GridStep = Math.Max((BoundaryXMax - BoundaryXMin) / 2.0, (BoundaryYMax - BoundaryYMin) / 2.0);
                _calibration.GridXMin = BoundaryXMin;
                _calibration.GridXMax = BoundaryXMax;
                _calibration.GridYMin = BoundaryYMin;
                _calibration.GridYMax = BoundaryYMax;

                try
                {
                    CalibrationStore.Save(_calibration);
                }
                catch (Exception saveError)
                {
                    _calibration.Transform = oldTransform;
                    _calibration.GridCenterX = oldCenterX;
                    _calibration.GridCenterY = oldCenterY;
                    _calibration.GridStep = oldStep;
                    _calibration.GridXMin = oldXMin;
                    _calibration.GridXMax = oldXMax;
                    _calibration.GridYMin = oldYMin;
                    _calibration.GridYMax = oldYMax;
                    throw new InvalidOperationException($"保存 calibration.json 失败：{saveError.Message}；已恢复旧标定状态");
                }

                ReportText = BuildFitReport(
                    transform, averageResidual, maxResidual, maxPointIndex, settings.MaxResidualMm, true, "");
                StatusText = "九点标定完成：残差达标，已更新 CalibrationState 并保存 calibration.json";
            }
            catch (OperationCanceledException)
            {
                CalibrationMotion.StopAll();
                if (_currentLoopRow != null) _currentLoopRow.Status = "已取消";
                _currentLoopRow = null;
                ProgressText = $"进度：{_collected.Count}/9（已取消）";
                StatusText = "已取消：已发送 X/Y/Z 停止，剩余点未执行";
                ErrorText = $"已取消「{_currentStep}」；工件状态：{_workpieceState}；已发送 X/Y/Z 停止；未保存九点矩阵，旧标定保持不变";
                ReportText = fitReportOnFailure ?? BuildAbortedReport("已取消", _currentStep, _workpieceState, _priorReport);
            }
            catch (Exception e)
            {
                CalibrationMotion.StopAll();
                if (_currentLoopRow != null) _currentLoopRow.Status = "失败";
                _currentLoopRow = null;
                StatusText = "九点标定失败：已停止运动，剩余点未执行";
                ErrorText = $"「{_currentStep}」失败：{e.Message}；工件状态：{_workpieceState}；已发送 X/Y/Z 停止";
                ReportText = fitReportOnFailure ?? BuildAbortedReport("失败", _currentStep, _workpieceState, _priorReport);
            }
            finally
            {
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanCancel))]
        private void Cancel()
        {
            if (!IsRunning) return;
            CalibrationMotion.StopAll();
            StatusText = "正在取消：已发送 X/Y/Z 停止…";
            _operationCts?.Cancel();
        }

        private CancellationTokenSource BeginOperation()
        {
            var cts = new CancellationTokenSource();
            _operationCts = cts;
            IsRunning = true;
            return cts;
        }

        private void EndOperation(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_operationCts, cts)) _operationCts = null;
            cts.Dispose();
            IsRunning = false;
        }

        private static bool IsInsideBounds(double x, double y, double toleranceMm)
        {
            return x >= BoundaryXMin - toleranceMm && x <= BoundaryXMax + toleranceMm
                && y >= BoundaryYMin - toleranceMm && y <= BoundaryYMax + toleranceMm;
        }

        private static string BuildPointResultText(
            int index, double targetX, double targetY,
            double mposX, double mposY, double centerX, double centerY,
            NinePointSettings settings, GrayImageFrame frame, CircleResult circle, DateTime capturedAt)
        {
            return
                $"点 {index}/9\n" +
                $"目标圆心：X={targetX:F3} mm  Y={targetY:F3} mm\n" +
                $"实际 MPOS：X={mposX:F3} mm  Y={mposY:F3} mm\n" +
                $"吸嘴偏移：X={settings.OffsetX:F3} mm  Y={settings.OffsetY:F3} mm\n" +
                $"圆心机械坐标（MPOS+偏移）：X={centerX:F3} mm  Y={centerY:F3} mm\n" +
                $"拍照 RequestId：{frame.RequestId}\n" +
                $"抓拍时间：{capturedAt:HH:mm:ss.fff}，皮带速度 {frame.BeltSpeed:F1} mm/s\n" +
                $"图像：{frame.Width}×{frame.Height} Mono8\n" +
                $"圆心像素：({circle.CenterX:F1}, {circle.CenterY:F1}) px\n" +
                $"直径：{circle.Diameter:F1} px，圆度：{circle.Circularity:F3}";
        }

        private static string BuildFitReport(
            AffineTransform transform, double averageResidual, double maxResidual,
            int maxPointIndex, double threshold, bool saved, string reason)
        {
            var sb = new StringBuilder();
            sb.AppendLine("九点拟合报告（像素 → 机械 mm）：");
            sb.AppendLine($"  X = {transform.A:F6} × u + {transform.B:F6} × v + {transform.C:F3}");
            sb.AppendLine($"  Y = {transform.D:F6} × u + {transform.E:F6} × v + {transform.F:F3}");
            sb.AppendLine(
                $"平均残差：{averageResidual:F3} mm；最大残差：{maxResidual:F3} mm（第 {maxPointIndex} 点）；允许阈值：{threshold:F3} mm");
            if (saved)
            {
                sb.AppendLine("结果：残差达标，已更新 CalibrationState 并保存到 calibration.json；已有像素当量保持不变。");
            }
            else
            {
                sb.AppendLine("结果：未保存、未覆盖旧标定矩阵。" + (string.IsNullOrEmpty(reason) ? "" : $" 原因：{reason}。"));
            }
            sb.AppendLine("仿真说明：标定工件释放/吸起为 Unity 模拟动作（无真空 IO 仿真），不影响普通传送带飞拍。");
            return sb.ToString().TrimEnd();
        }

        private static string BuildAbortedReport(string outcome, string step, string workpieceState, string priorReport)
        {
            return
                $"九点标定{outcome}，未写入 calibration.json。\n" +
                $"中止步骤：{step}\n" +
                $"工件状态：{workpieceState}\n" +
                "轴状态：已发送 X/Y/Z 停止\n\n" +
                "旧标定状态（保持不变）：\n" + priorReport;
        }

        private string DescribeExistingCalibration()
        {
            var sb = new StringBuilder();
            if (_calibration.Transform is AffineTransform transform)
            {
                sb.AppendLine("当前 calibration.json 中已有的九点矩阵：");
                sb.AppendLine($"  X = {transform.A:F6} × u + {transform.B:F6} × v + {transform.C:F3}");
                sb.AppendLine($"  Y = {transform.D:F6} × u + {transform.E:F6} × v + {transform.F:F3}");
                if (_calibration.GridXMax > _calibration.GridXMin && _calibration.GridYMax > _calibration.GridYMin)
                {
                    sb.AppendLine(
                        $"  覆盖范围：X {_calibration.GridXMin:F3} ~ {_calibration.GridXMax:F3} mm，" +
                        $"Y {_calibration.GridYMin:F3} ~ {_calibration.GridYMax:F3} mm");
                }
            }
            else
            {
                sb.AppendLine("当前 calibration.json 中尚无有效九点矩阵。");
            }

            sb.AppendLine(_calibration.MmPerPx is double mmPerPx
                ? $"已保存像素当量：{mmPerPx:F5} mm/px（九点标定不会修改它）。"
                : "尚未保存像素当量（九点标定不会生成 mm/px）。");
            return sb.ToString().TrimEnd();
        }

        private static bool TryParseNumber(string text, string label, out double value, out string error)
        {
            if (!double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
                    CultureInfo.InvariantCulture, out value)
                || !double.IsFinite(value))
            {
                value = 0;
                error = $"参数「{label}」不是有效数字";
                return false;
            }
            error = "";
            return true;
        }

        private sealed record NinePointSettings(
            double OffsetX, double OffsetY,
            double PlaceZ, double LiftZ,
            double ParkX, double ParkY,
            double Speed, double MoveTimeoutSeconds,
            double MaxResidualMm);
    }
}
