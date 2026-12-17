using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels
{
    public partial class PalletCellViewModel : ObservableObject
    {
        public int Row { get; }
        public int Col { get; }
        public string Label => $"({Row},{Col})";
        public string CoordinateText { get; }

        [ObservableProperty]
        private bool _isOccupied;

        [ObservableProperty]
        private string _statusText = "空";

        public PalletCellViewModel(int row, int col, double x, double y)
        {
            Row = row;
            Col = col;
            CoordinateText = $"{x:F0},{y:F0}";
        }

        partial void OnIsOccupiedChanged(bool value)
        {
            StatusText = value ? "已放" : "空";
        }
    }

    public sealed class ProductionRecordRow
    {
        public int Index { get; init; }
        public DateTime Time { get; init; }
        public string Outcome { get; init; } = "";
        public string CellText { get; init; } = "—";
        public string PixelText { get; init; } = "—";
        public string DiameterText { get; init; } = "—";
        public string CircularityText { get; init; } = "—";
        public string MachineText { get; init; } = "—";
        public string RequestIdsText { get; init; } = "—";
        public string Detail { get; init; } = "";
    }

    // 单件自动分拣：单件循环按钮驱动一次完整状态机，记录、料盘占用和计数只在循环成功后更新。
    public partial class ProductionViewModel : PageViewModelBase
    {
        private readonly CalibrationState _calibration;
        private readonly UnitySimulationHost _unityHost;
        private readonly DispatcherTimer _timer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };

        private enum CycleOutcome
        {
            OkPlaced,
            NgPassed,
            Failed
        }

        // Unity ConveyorLine.spawnSpacingMm 的默认值，连续模式要求 NG 放行后不能把下一件送过飞拍线
        private const double UnityWorkpieceSpacingMm = 600;

        private CancellationTokenSource? _operationCts;
        private int _nextRecordIndex = 1;
        private volatile bool _stopContinuousRequested;
        private bool _suppressSettingsSave;

        [ObservableProperty]
        private string _offsetXText = "0";

        [ObservableProperty]
        private string _offsetYText = "0";

        [ObservableProperty]
        private string _pickZText = "-67.8";

        [ObservableProperty]
        private string _placeZText = "-47.8";

        [ObservableProperty]
        private string _liftZText = "0";

        [ObservableProperty]
        private string _speedText = "200";

        [ObservableProperty]
        private string _moveTimeoutText = "10";

        [ObservableProperty]
        private string _standardDiameterText = "20";

        [ObservableProperty]
        private string _diameterToleranceText = "1";

        [ObservableProperty]
        private string _minCircularityText = "0.8";

        [ObservableProperty]
        private string _conveyorSpeedText = "200";

        [ObservableProperty]
        private string _clearDistanceText = "450";

        [ObservableProperty]
        private string _triggerTimeoutText = "15";

        [ObservableProperty]
        private string _positionToleranceText = "0.5";

        [ObservableProperty]
        private bool _forceNextNg;

        [ObservableProperty]
        private bool _simulateVacuumFailure;

        [ObservableProperty]
        private bool _isRunning;

        [ObservableProperty]
        private string _statusText = "未开始";

        [ObservableProperty]
        private string _stepText = "—";

        [ObservableProperty]
        private string _detailText = "—";

        [ObservableProperty]
        private string _errorText = "";

        [ObservableProperty]
        private string _recognitionText = "尚无识别结果";

        [ObservableProperty]
        private string _coordinateText = "—";

        [ObservableProperty]
        private string _requestIdText = "—";

        [ObservableProperty]
        private string _liveMposText = "实时 MPOS：—";

        [ObservableProperty]
        private string _imageLinkStatus = "图像链路：未监听";

        [ObservableProperty]
        private BitmapSource? _captureImage;

        [ObservableProperty]
        private string _palletSummaryText = "";

        [ObservableProperty]
        private string _fullPalletText = "";

        [ObservableProperty]
        private int _palletPlacedCount;

        [ObservableProperty]
        private int _okTotalCount;

        [ObservableProperty]
        private int _ngCount;

        [ObservableProperty]
        private int _failCount;

        [ObservableProperty]
        private bool _isContinuousRunning;

        [ObservableProperty]
        private bool _isStopRequested;

        [ObservableProperty]
        private int _continuousCurrentIndex;

        [ObservableProperty]
        private int _continuousRunOk;

        [ObservableProperty]
        private int _continuousRunNg;

        [ObservableProperty]
        private int _continuousRunFail;

        [ObservableProperty]
        private string _continuousRunText = "连续分拣：未运行";

        public int PalletCapacity { get; private set; }
        public int PalletRows { get; private set; }
        public int PalletColumns { get; private set; }

        public string PalletProgressText => $"{PalletPlacedCount}/{PalletCapacity}";

        public string ContinuousCountsText =>
            $"本次连续已完成 {ContinuousRunOk + ContinuousRunNg + ContinuousRunFail} 件：" +
            $"OK {ContinuousRunOk}，NG {ContinuousRunNg}，失败 {ContinuousRunFail}；" +
            $"料盘占用 {PalletPlacedCount}/{PalletCapacity}";

        public ObservableCollection<PalletCellViewModel> PalletCells { get; } = new();
        public ObservableCollection<ProductionRecordRow> Records { get; } = new();

        public bool CanStart => !IsRunning;
        public bool CanStartContinuous => !IsRunning;
        public bool CanCancel => IsRunning;
        public bool CanStopContinuous => IsContinuousRunning && !IsStopRequested;
        public bool CanResetPallet => !IsRunning;
        public bool CanEditParameters => !IsRunning;

        public ProductionViewModel(CalibrationState calibration, UnitySimulationHost unityHost) : base("生产记录")
        {
            _calibration = calibration;
            _unityHost = unityHost;

            LoadSettings();
            BuildPalletCells();
            _timer.Tick += (_, _) => RefreshLiveStatus();
        }

        private void LoadSettings()
        {
            ProductionParams settings = ProductionSettingsStore.Load();
            _suppressSettingsSave = true;
            try
            {
                OffsetXText = settings.OffsetX.ToString(CultureInfo.InvariantCulture);
                OffsetYText = settings.OffsetY.ToString(CultureInfo.InvariantCulture);
                PickZText = settings.PickZ.ToString(CultureInfo.InvariantCulture);
                PlaceZText = settings.PlaceZ.ToString(CultureInfo.InvariantCulture);
                LiftZText = settings.LiftZ.ToString(CultureInfo.InvariantCulture);
                SpeedText = settings.Speed.ToString(CultureInfo.InvariantCulture);
                MoveTimeoutText = settings.MoveTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
                StandardDiameterText = settings.StandardDiameterMm.ToString(CultureInfo.InvariantCulture);
                DiameterToleranceText = settings.DiameterToleranceMm.ToString(CultureInfo.InvariantCulture);
                MinCircularityText = settings.MinCircularity.ToString(CultureInfo.InvariantCulture);
                ConveyorSpeedText = settings.ConveyorSpeed.ToString(CultureInfo.InvariantCulture);
                ClearDistanceText = settings.ClearDistanceMm.ToString(CultureInfo.InvariantCulture);
                TriggerTimeoutText = settings.TriggerTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
                PositionToleranceText = settings.PositionToleranceMm.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _suppressSettingsSave = false;
            }
        }

        private ProductionParams ToParams(ProductionCycleSettings settings) => new()
        {
            OffsetX = settings.OffsetX,
            OffsetY = settings.OffsetY,
            PickZ = settings.PickZ,
            PlaceZ = settings.PlaceZ,
            LiftZ = settings.LiftZ,
            Speed = settings.Speed,
            MoveTimeoutSeconds = settings.MoveTimeoutSeconds,
            StandardDiameterMm = settings.StandardDiameterMm,
            DiameterToleranceMm = settings.DiameterToleranceMm,
            MinCircularity = settings.MinCircularity,
            ConveyorSpeed = settings.ConveyorSpeed,
            ClearDistanceMm = settings.ClearDistanceMm,
            TriggerTimeoutSeconds = settings.TriggerTimeoutSeconds,
            PositionToleranceMm = settings.PositionToleranceMm
        };

        private void SaveSettingsIfValid()
        {
            if (_suppressSettingsSave) return;
            if (!TryReadSettings(out ProductionCycleSettings settings, out _)) return;
            try
            {
                ProductionSettingsStore.Save(ToParams(settings));
            }
            catch (Exception)
            {
                // 输入过程中的自动保存失败不打断编辑，点击开始时会再次保存并提示错误
            }
        }

        partial void OnOffsetXTextChanged(string value) => SaveSettingsIfValid();
        partial void OnOffsetYTextChanged(string value) => SaveSettingsIfValid();
        partial void OnPickZTextChanged(string value) => SaveSettingsIfValid();
        partial void OnPlaceZTextChanged(string value) => SaveSettingsIfValid();
        partial void OnLiftZTextChanged(string value) => SaveSettingsIfValid();
        partial void OnSpeedTextChanged(string value) => SaveSettingsIfValid();
        partial void OnMoveTimeoutTextChanged(string value) => SaveSettingsIfValid();
        partial void OnStandardDiameterTextChanged(string value) => SaveSettingsIfValid();
        partial void OnDiameterToleranceTextChanged(string value) => SaveSettingsIfValid();
        partial void OnMinCircularityTextChanged(string value) => SaveSettingsIfValid();
        partial void OnConveyorSpeedTextChanged(string value) => SaveSettingsIfValid();
        partial void OnClearDistanceTextChanged(string value) => SaveSettingsIfValid();
        partial void OnTriggerTimeoutTextChanged(string value) => SaveSettingsIfValid();
        partial void OnPositionToleranceTextChanged(string value) => SaveSettingsIfValid();

        public void Start()
        {
            RefreshLiveStatus();
            _timer.Start();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        partial void OnIsRunningChanged(bool value)
        {
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanStartContinuous));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(CanResetPallet));
            OnPropertyChanged(nameof(CanEditParameters));
            StartCycleCommand.NotifyCanExecuteChanged();
            StartContinuousCommand.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
            ResetPalletCommand.NotifyCanExecuteChanged();
        }

        partial void OnIsContinuousRunningChanged(bool value)
        {
            OnPropertyChanged(nameof(CanStopContinuous));
            StopContinuousCommand.NotifyCanExecuteChanged();
        }

        partial void OnIsStopRequestedChanged(bool value)
        {
            OnPropertyChanged(nameof(CanStopContinuous));
            StopContinuousCommand.NotifyCanExecuteChanged();
        }

        partial void OnPalletPlacedCountChanged(int value)
        {
            OnPropertyChanged(nameof(PalletProgressText));
            OnPropertyChanged(nameof(ContinuousCountsText));
        }

        partial void OnContinuousRunOkChanged(int value)
        {
            OnPropertyChanged(nameof(ContinuousCountsText));
        }

        partial void OnContinuousRunNgChanged(int value)
        {
            OnPropertyChanged(nameof(ContinuousCountsText));
        }

        partial void OnContinuousRunFailChanged(int value)
        {
            OnPropertyChanged(nameof(ContinuousCountsText));
        }

        private void BuildPalletCells()
        {
            PalletCells.Clear();
            if (!PalletService.TryValidate(_calibration.Pallet, out string error))
            {
                PalletCapacity = 0;
                PalletRows = 0;
                PalletColumns = 0;
                PalletSummaryText = "料盘不可用：" + error;
                OnPropertyChanged(nameof(PalletProgressText));
                OnPropertyChanged(nameof(PalletRows));
                OnPropertyChanged(nameof(PalletColumns));
                return;
            }

            PalletConfig config = _calibration.Pallet!;
            for (int row = 0; row < config.Rows; row++)
            {
                for (int col = 0; col < config.Columns; col++)
                {
                    if (!PalletService.TryGetCellCenter(config, row, col, out double x, out double y, out string cellError))
                    {
                        PalletCells.Clear();
                        PalletCapacity = 0;
                        PalletRows = 0;
                        PalletColumns = 0;
                        PalletSummaryText = "料盘不可用：" + cellError;
                        OnPropertyChanged(nameof(PalletProgressText));
                        OnPropertyChanged(nameof(PalletRows));
                        OnPropertyChanged(nameof(PalletColumns));
                        return;
                    }
                    PalletCells.Add(new PalletCellViewModel(row, col, x, y));
                }
            }

            PalletCapacity = config.Rows * config.Columns;
            PalletRows = config.Rows;
            PalletColumns = config.Columns;
            PalletSummaryText =
                $"料盘 {config.Rows}×{config.Columns}（共 {PalletCapacity} 格）；基准 ({config.BaseX:0.###}, {config.BaseY:0.###}) mm，" +
                $"横向格距 {config.ColumnSpacing:0.###} mm，纵向格距 {config.RowSpacing:0.###} mm，单位 {config.Unit}";
            OnPropertyChanged(nameof(PalletProgressText));
            OnPropertyChanged(nameof(PalletRows));
            OnPropertyChanged(nameof(PalletColumns));
        }

        private void RefreshLiveStatus()
        {
            ImageLinkStatus = !_unityHost.IsRunning
                ? "图像链路：未监听（请先在实时监控页开启 Unity 仿真）"
                : _unityHost.IsImageConnected
                    ? "图像链路：已连接 (9001)"
                    : "图像链路：监听中，等待 Unity 连接…";

            if (!MotionService.IsConnected)
            {
                LiveMposText = "实时 MPOS：X=—  Y=—  Z=—  传送带=—（控制器未连接）";
                return;
            }

            int errorX = MotionService.GetMpos(MotionService.AxisX, out float x);
            int errorY = MotionService.GetMpos(MotionService.AxisY, out float y);
            int errorZ = MotionService.GetMpos(MotionService.AxisZ, out float z);
            int errorBelt = MotionService.GetMpos(MotionService.AxisConveyor, out float belt);
            int errorBeltSpeed = MotionService.GetMspeed(MotionService.AxisConveyor, out float beltSpeed);
            if (errorX != 0 || errorY != 0 || errorZ != 0 || errorBelt != 0 || errorBeltSpeed != 0)
            {
                LiveMposText =
                    $"实时 MPOS 读取失败：X {errorX}，Y {errorY}，Z {errorZ}，传送带 {errorBelt}，速度 {errorBeltSpeed}";
                return;
            }

            LiveMposText =
                $"实时 MPOS：X={x:F3}  Y={y:F3}  Z={z:F3} mm；传送带 MPOS={belt:F3} mm，速度={beltSpeed:F1} mm/s";
        }

        private bool TryReadSettings(out ProductionCycleSettings settings, out string error)
        {
            settings = new ProductionCycleSettings();
            if (!TryParseNumber(OffsetXText, "吸嘴偏移 X", out double offsetX, out error)
                || !TryParseNumber(OffsetYText, "吸嘴偏移 Y", out double offsetY, out error)
                || !TryParseNumber(PickZText, "Z 抓取高度", out double pickZ, out error)
                || !TryParseNumber(PlaceZText, "Z 放料高度", out double placeZ, out error)
                || !TryParseNumber(LiftZText, "Z 抬升高度", out double liftZ, out error)
                || !TryParseNumber(SpeedText, "速度", out double speed, out error)
                || !TryParseNumber(MoveTimeoutText, "到位超时", out double moveTimeout, out error)
                || !TryParseNumber(StandardDiameterText, "标准直径", out double standardDiameter, out error)
                || !TryParseNumber(DiameterToleranceText, "直径公差", out double diameterTolerance, out error)
                || !TryParseNumber(MinCircularityText, "最小圆度", out double minCircularity, out error)
                || !TryParseNumber(ConveyorSpeedText, "传送带速度", out double conveyorSpeed, out error)
                || !TryParseNumber(ClearDistanceText, "NG 放行距离", out double clearDistance, out error)
                || !TryParseNumber(TriggerTimeoutText, "飞拍触发超时", out double triggerTimeout, out error)
                || !TryParseNumber(PositionToleranceText, "到位允许偏差", out double positionTolerance, out error))
            {
                return false;
            }

            settings.Speed = speed;
            settings.MoveTimeoutSeconds = moveTimeout;
            settings.PickZ = pickZ;
            settings.PlaceZ = placeZ;
            settings.LiftZ = liftZ;
            settings.OffsetX = offsetX;
            settings.OffsetY = offsetY;
            settings.StandardDiameterMm = standardDiameter;
            settings.DiameterToleranceMm = diameterTolerance;
            settings.MinCircularity = minCircularity;
            settings.ConveyorSpeed = conveyorSpeed;
            settings.ClearDistanceMm = clearDistance;
            settings.TriggerTimeoutSeconds = triggerTimeout;
            settings.PositionToleranceMm = positionTolerance;
            settings.ForceNextNg = ForceNextNg;
            settings.SimulateVacuumFailure = SimulateVacuumFailure;
            error = "";
            return true;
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

        private bool TryPrepareStartup(out ProductionCycleSettings settings, out bool isParamError, out string error)
        {
            isParamError = false;
            if (!TryReadSettings(out settings, out error))
            {
                isParamError = true;
                return false;
            }
            if (!_suppressSettingsSave)
            {
                try
                {
                    ProductionSettingsStore.Save(ToParams(settings));
                }
                catch (Exception saveError)
                {
                    isParamError = true;
                    error = $"保存生产流程参数失败：{saveError.Message}";
                    return false;
                }
            }

            if (_calibration.Transform == null)
            {
                error = "缺少九点标定矩阵，请先在「标定」页完成九点标定";
                return false;
            }
            if (_calibration.MmPerPx is not double mmPerPx || !double.IsFinite(mmPerPx) || mmPerPx <= 0)
            {
                error = "缺少有效的像素当量 MmPerPx，请先在「标定」页完成像素当量标定";
                return false;
            }
            if (!PalletService.TryValidate(_calibration.Pallet, out string palletError))
            {
                error = palletError;
                return false;
            }
            if (PalletCells.Count == 0 && PalletCapacity == 0)
            {
                error = string.IsNullOrEmpty(PalletSummaryText) ? "料盘配置无效，无法分拣" : PalletSummaryText;
                return false;
            }
            if (!MotionService.IsConnected)
            {
                error = "控制器未连接，请先到「实时监控」页连接控制器";
                return false;
            }
            if (!_unityHost.IsRunning || !_unityHost.IsImageConnected)
            {
                error = "Unity 仿真服务未开启或图像链路未连接，请先在「实时监控」页开启 Unity 仿真并确认 Unity 已连接";
                return false;
            }
            error = "";
            return true;
        }

        private PalletCellViewModel? FindFirstEmptyCell()
        {
            foreach (var cell in PalletCells)
            {
                if (!cell.IsOccupied) return cell;
            }
            return null;
        }

        private string? CheckRuntimeEnvironment()
        {
            if (!MotionService.IsConnected)
                return "控制器未连接或已断开，请到「实时监控」页检查连接";
            if (!_unityHost.IsRunning)
                return "Unity 仿真服务未开启，请先在「实时监控」页开启 Unity 仿真";
            if (!_unityHost.IsImageConnected)
                return "Unity 图像链路未连接，请确认 Unity 已启动并连上 9001";
            if (!PalletService.TryValidate(_calibration.Pallet, out string palletError))
                return palletError;
            if (PalletCells.Count == 0)
                return string.IsNullOrEmpty(PalletSummaryText) ? "料盘配置无效，无法分拣" : PalletSummaryText;
            return null;
        }

        private void ResetDisplayForStart(PalletCellViewModel nextCell)
        {
            ErrorText = "";
            StepText = "准备启动";
            DetailText = $"下一次目标格位：({nextCell.Row},{nextCell.Col}) @ ({nextCell.CoordinateText}) mm";
            RecognitionText = "等待识别";
            CoordinateText = "—";
            RequestIdText = "—";
            CaptureImage = null;
            FullPalletText = "";
        }

        private void ApplyProgress(ProductionProgress progress)
        {
            StepText = progress.Step;
            DetailText = progress.Detail;
            if (progress.Image != null)
            {
                CaptureImage = progress.Image;
                if (progress.Circle != null)
                {
                    string diameterText = progress.DiameterMm is double d ? $"{d:F2} mm" : "—";
                    RecognitionText =
                        $"圆心 ({progress.Circle.CenterX:F1}, {progress.Circle.CenterY:F1}) px；" +
                        $"直径 {progress.Circle.Diameter:F1} px = {diameterText}；圆度 {progress.Circle.Circularity:F3}";
                }
                else if (!string.IsNullOrEmpty(progress.VisionMessage))
                {
                    RecognitionText = "识别结果：" + progress.VisionMessage.Replace("\n", "；");
                }
            }
            if (progress.CaptureRequestId != 0)
                RequestIdText = $"拍照 RequestId：{progress.CaptureRequestId}";

            if (IsContinuousRunning)
            {
                ContinuousRunText = _stopContinuousRequested
                    ? $"停止请求已收到，当前第 {ContinuousCurrentIndex} 件完成后停止（当前：{progress.Step}）"
                    : $"连续分拣运行中：当前第 {ContinuousCurrentIndex} 件 — {progress.Step}";
            }
        }

        private void ResetContinuousRunCounters()
        {
            ContinuousCurrentIndex = 0;
            ContinuousRunOk = 0;
            ContinuousRunNg = 0;
            ContinuousRunFail = 0;
            IsStopRequested = false;
            _stopContinuousRequested = false;
            ContinuousRunText = "连续分拣：准备启动";
            OnPropertyChanged(nameof(ContinuousCountsText));
        }

        private string BuildContinuousSummary()
        {
            return $"本次完成 {ContinuousRunOk + ContinuousRunNg + ContinuousRunFail} 件" +
                   $"（OK {ContinuousRunOk}，NG {ContinuousRunNg}，失败 {ContinuousRunFail}），" +
                   $"料盘占用 {PalletPlacedCount}/{PalletCapacity}";
        }

        [RelayCommand(CanExecute = nameof(CanStart))]
        private async Task StartCycleAsync()
        {
            if (IsRunning) return;

            if (!TryPrepareStartup(out ProductionCycleSettings settings, out bool isParamError, out string error))
            {
                ErrorText = error;
                StatusText = isParamError ? "参数错误，未启动" : "启动前检查失败，未启动";
                return;
            }

            PalletCellViewModel? nextCell = FindFirstEmptyCell();
            if (nextCell == null)
            {
                FullPalletText = $"料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘后点击「换盘/清空料盘」";
                ErrorText = FullPalletText;
                StatusText = "料盘已满，未启动";
                return;
            }

            ResetDisplayForStart(nextCell);

            ForceNextNg = false;
            SimulateVacuumFailure = false;

            var cts = BeginOperation();
            StatusText = "运行中…";

            try
            {
                var result = await ProductionService.RunOneCycleAsync(
                    _calibration, _unityHost, settings, nextCell.Row, nextCell.Col, ApplyProgress, cts.Token);
                ApplyResult(result);
            }
            finally
            {
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanStartContinuous))]
        private async Task StartContinuousAsync()
        {
            if (IsRunning) return;

            if (!TryPrepareStartup(out ProductionCycleSettings settings, out bool isParamError, out string error))
            {
                ErrorText = error;
                StatusText = isParamError ? "参数错误，未启动" : "启动前检查失败，未启动";
                ContinuousRunText = "连续分拣：未启动";
                return;
            }
            if (settings.ClearDistanceMm + 50 > UnityWorkpieceSpacingMm)
            {
                ErrorText =
                    $"连续分拣要求「NG 放行距离」不超过 {UnityWorkpieceSpacingMm - 50:F0} mm" +
                    $"（Unity 工件间距 {UnityWorkpieceSpacingMm:F0} mm，需留出停带余量，否则下一件会越过飞拍线漏触发）";
                StatusText = "启动前检查失败，未启动";
                ContinuousRunText = "连续分拣：未启动";
                return;
            }

            PalletCellViewModel? nextCell = FindFirstEmptyCell();
            if (nextCell == null)
            {
                FullPalletText = $"料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘后点击「换盘/清空料盘」";
                ErrorText = FullPalletText;
                StatusText = "料盘已满，未启动";
                ContinuousRunText = "连续分拣：未启动（料盘已满）";
                return;
            }

            ResetDisplayForStart(nextCell);
            bool forceNextNgOnce = ForceNextNg;
            bool simulateVacuumFailureOnce = SimulateVacuumFailure;
            ForceNextNg = false;
            SimulateVacuumFailure = false;

            ResetContinuousRunCounters();
            IsContinuousRunning = true;
            var cts = BeginOperation();
            StatusText = "连续分拣运行中…";
            int pieceIndex = 0;

            try
            {
                while (true)
                {
                    if (_stopContinuousRequested)
                    {
                        StatusText = $"连续分拣已停止：按停止请求未启动下一件；{BuildContinuousSummary()}";
                        ContinuousRunText = "连续分拣已停止：按停止请求停止";
                        break;
                    }

                    string? envError = CheckRuntimeEnvironment();
                    if (envError != null)
                    {
                        ErrorText = envError;
                        StatusText = $"连续分拣已停止：{envError}；未启动下一件；{BuildContinuousSummary()}";
                        ContinuousRunText = "连续分拣已停止：启动下一件前检查失败";
                        break;
                    }

                    nextCell = FindFirstEmptyCell();
                    if (nextCell == null)
                    {
                        FullPalletText = $"料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘后点击「换盘/清空料盘」";
                        StatusText = $"连续分拣已停止：料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘后点击「换盘/清空料盘」；{BuildContinuousSummary()}";
                        ContinuousRunText = $"连续分拣已停止：料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘";
                        break;
                    }

                    pieceIndex++;
                    ContinuousCurrentIndex = pieceIndex;
                    int row = nextCell.Row;
                    int col = nextCell.Col;
                    ErrorText = "";
                    RecognitionText = "等待识别";
                    CoordinateText = "—";
                    RequestIdText = "—";
                    CaptureImage = null;
                    StepText = $"连续分拣第 {pieceIndex} 件：准备启动";
                    DetailText = $"目标格位：({row},{col}) @ ({nextCell.CoordinateText}) mm";
                    ContinuousRunText = $"连续分拣运行中：当前第 {pieceIndex} 件 — 准备启动";

                    settings.ForceNextNg = pieceIndex == 1 && forceNextNgOnce;
                    settings.SimulateVacuumFailure = pieceIndex == 1 && simulateVacuumFailureOnce;

                    var result = await ProductionService.RunOneCycleAsync(
                        _calibration, _unityHost, settings, row, col, ApplyProgress, cts.Token);
                    settings.ForceNextNg = false;
                    settings.SimulateVacuumFailure = false;

                    CycleOutcome outcome = ApplyResult(result);
                    if (outcome == CycleOutcome.OkPlaced) ContinuousRunOk++;
                    else if (outcome == CycleOutcome.NgPassed) ContinuousRunNg++;
                    else ContinuousRunFail++;

                    if (outcome == CycleOutcome.Failed)
                    {
                        string reason = result.Canceled ? "已取消" : "失败";
                        StatusText =
                            $"连续分拣已停止：第 {pieceIndex} 件{reason}（当前工步：{result.Step}），" +
                            $"{BuildContinuousSummary()}；未启动下一件";
                        ContinuousRunText = $"连续分拣已停止：第 {pieceIndex} 件{reason}，未启动下一件";
                        break;
                    }

                    if (FindFirstEmptyCell() == null)
                    {
                        FullPalletText = $"料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘后点击「换盘/清空料盘」";
                        StatusText =
                            $"连续分拣已停止：第 {pieceIndex} 件已放料，料盘已满（{PalletPlacedCount}/{PalletCapacity}），" +
                            $"请换盘后点击「换盘/清空料盘」；{BuildContinuousSummary()}";
                        ContinuousRunText = $"连续分拣已停止：料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘";
                        break;
                    }

                    if (_stopContinuousRequested)
                    {
                        StatusText =
                            $"连续分拣已停止：第 {pieceIndex} 件已完成，按停止请求未启动下一件；{BuildContinuousSummary()}";
                        ContinuousRunText = $"连续分拣已停止：第 {pieceIndex} 件完成后按停止请求停止";
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                ProductionService.StopAllMotion();
                ErrorText = $"连续分拣异常停止：{e.Message}";
                StatusText = $"连续分拣异常停止：{e.Message}；已发送 X/Y/Z 与传送带停止；{BuildContinuousSummary()}";
                ContinuousRunText = "连续分拣异常停止";
            }
            finally
            {
                IsContinuousRunning = false;
                IsStopRequested = false;
                _stopContinuousRequested = false;
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanStopContinuous))]
        private void StopContinuous()
        {
            if (!IsContinuousRunning || _stopContinuousRequested) return;
            _stopContinuousRequested = true;
            IsStopRequested = true;
            StatusText = $"停止请求已收到，当前工件（第 {ContinuousCurrentIndex} 件）完成后停止";
            ContinuousRunText = $"停止请求已收到，当前第 {ContinuousCurrentIndex} 件完成后停止（当前：{StepText}）";
        }

        private CycleOutcome ApplyResult(ProductionCycleResult result)
        {
            bool okPlaced = result.Success && result.IsOk;
            bool ngPassed = result.Success && result.IsNg;
            string cellConflictError = "";

            if (okPlaced)
            {
                var cell = PalletCells.FirstOrDefault(c => c.Row == result.Row && c.Col == result.Col);
                if (cell == null || cell.IsOccupied)
                {
                    okPlaced = false;
                    cellConflictError =
                        $"内部状态错误：目标格位 ({result.Row},{result.Col}) 已被占用或不存在，未计入成功放料";
                    FailCount++;
                    ErrorText = cellConflictError;
                    StatusText = "放料完成但格位状态冲突，请检查料盘";
                }
                else
                {
                    cell.IsOccupied = true;
                    PalletPlacedCount++;
                    OkTotalCount++;
                    StatusText =
                        $"OK 已放料至格位 ({result.Row},{result.Col}) = ({result.CellX:F3}, {result.CellY:F3}) mm";
                    if (PalletPlacedCount >= PalletCapacity && PalletCapacity > 0)
                    {
                        FullPalletText = $"料盘已满（{PalletPlacedCount}/{PalletCapacity}），请换盘后点击「换盘/清空料盘」";
                        StatusText += "；料盘已满，请换盘";
                    }
                }
            }
            else if (ngPassed)
            {
                NgCount++;
                StatusText = $"NG 已记录并放行：{result.NgReason}；未抓取、未占用料盘格";
            }
            else
            {
                FailCount++;
                StatusText = result.Canceled
                    ? $"已取消（当前工步：{result.Step}）"
                    : $"失败（当前工步：{result.Step}）";
                ErrorText = result.Error;
            }

            StepText = result.Success
                ? result.Step
                : $"{(result.Canceled ? "已取消" : "失败")}：{result.Step}";
            if (result.Success)
            {
                DetailText = okPlaced
                    ? $"格位 ({result.Row},{result.Col}) 圆心=({result.CellX:F3},{result.CellY:F3}) mm；" +
                      $"圆心机械=({result.MachineX:F3},{result.MachineY:F3}) mm；抓取轴=({result.PickAxisX:F3},{result.PickAxisY:F3}) mm；" +
                      $"放料轴=({result.PlaceAxisX:F3},{result.PlaceAxisY:F3}) mm"
                    : ngPassed
                        ? $"NG 原因：{result.NgReason}；已放行 {result.BeltClearDistanceActual:F1} mm"
                        : cellConflictError;
            }

            if (result.DiameterPx > 0)
            {
                RecognitionText =
                    $"圆心 ({result.PixelX:F1}, {result.PixelY:F1}) px；" +
                    $"直径 {result.DiameterPx:F1} px = {result.DiameterMm:F2} mm；圆度 {result.Circularity:F3}；" +
                    $"{(result.IsNg ? "判定 NG" : "判定 OK")}";
            }

            if (result.HasMachineCoordinate)
            {
                string actual = okPlaced
                    ? $"抓取实际 MPOS=({result.ActualPickAxisX:F3},{result.ActualPickAxisY:F3}) mm，Z={result.ActualPickZ:F3} mm；" +
                      $"放料实际 MPOS=({result.ActualPlaceAxisX:F3},{result.ActualPlaceAxisY:F3}) mm，Z={result.ActualPlaceZ:F3} mm"
                    : "未进入抓取/放料运动";
                CoordinateText =
                    $"圆心机械坐标（像素→矩阵）=({result.MachineX:F3},{result.MachineY:F3}) mm；" +
                    $"吸嘴偏移=({result.OffsetX:F3},{result.OffsetY:F3}) mm；" +
                    $"抓取轴目标=({result.PickAxisX:F3},{result.PickAxisY:F3}) mm，放料轴目标=({result.PlaceAxisX:F3},{result.PlaceAxisY:F3}) mm；" +
                    $"料盘格 ({result.Row},{result.Col}) 中心=({result.CellX:F3},{result.CellY:F3}) mm；{actual}";
            }
            else if (result.Success && result.IsNg)
            {
                CoordinateText = "判定 NG，未做坐标换算、未抓取、未占用料盘格";
            }

            var idParts = new List<string>();
            if (result.MarkRequestId != 0) idParts.Add($"NG标记={result.MarkRequestId}");
            if (result.CaptureRequestId != 0) idParts.Add($"拍照={result.CaptureRequestId}");
            if (result.PickRequestId != 0) idParts.Add($"吸取={result.PickRequestId}");
            if (result.ReleaseRequestId != 0) idParts.Add($"释放={result.ReleaseRequestId}");
            if (idParts.Count > 0)
                RequestIdText = string.Join("；", idParts);

            string outcome = okPlaced ? "OK 已放料"
                : ngPassed ? "NG 已放行"
                : result.Canceled ? "已取消"
                : result.IsNg ? "NG 放行失败"
                : "失败";
            string cellText = okPlaced ? $"({result.Row},{result.Col})" : "—";
            string pixelText = result.DiameterPx > 0 ? $"({result.PixelX:F1},{result.PixelY:F1})" : "—";
            string diameterText = result.DiameterPx > 0 ? $"{result.DiameterMm:F2}" : "—";
            string circularityText = result.DiameterPx > 0 ? $"{result.Circularity:F3}" : "—";
            string machineText = result.HasMachineCoordinate ? $"({result.MachineX:F3},{result.MachineY:F3})" : "—";
            string requestText = idParts.Count > 0 ? string.Join(",", idParts) : "—";
            string detail;
            if (okPlaced)
            {
                detail =
                    $"圆心机械=({result.MachineX:F3},{result.MachineY:F3})；抓取轴=({result.PickAxisX:F3},{result.PickAxisY:F3})；" +
                    $"放料轴=({result.PlaceAxisX:F3},{result.PlaceAxisY:F3})；格位中心=({result.CellX:F3},{result.CellY:F3}) mm";
            }
            else if (ngPassed)
            {
                detail = $"NG：{result.NgReason}；传送带实际放行 {result.BeltClearDistanceActual:F1} mm，未抓取、未占格";
            }
            else
            {
                detail = !string.IsNullOrEmpty(cellConflictError) ? cellConflictError
                    : string.IsNullOrEmpty(result.Error) ? result.Step : result.Error;
            }

            Records.Insert(0, new ProductionRecordRow
            {
                Index = _nextRecordIndex++,
                Time = result.FinishedAt == default ? DateTime.Now : result.FinishedAt,
                Outcome = outcome,
                CellText = cellText,
                PixelText = pixelText,
                DiameterText = diameterText,
                CircularityText = circularityText,
                MachineText = machineText,
                RequestIdsText = requestText,
                Detail = detail
            });

            return okPlaced ? CycleOutcome.OkPlaced
                : ngPassed ? CycleOutcome.NgPassed
                : CycleOutcome.Failed;
        }

        [RelayCommand(CanExecute = nameof(CanCancel))]
        private void Cancel()
        {
            if (!IsRunning) return;
            ProductionService.StopAllMotion();
            StatusText = "正在取消：已发送 X/Y/Z 与传送带停止…";
            _operationCts?.Cancel();
        }

        [RelayCommand(CanExecute = nameof(CanResetPallet))]
        private void ResetPallet()
        {
            if (IsRunning) return;
            foreach (var cell in PalletCells)
                cell.IsOccupied = false;
            PalletPlacedCount = 0;
            FullPalletText = "";
            ErrorText = "";
            StatusText = "已换盘：料盘占用与当前盘计数已清零，累计产量与生产记录保留";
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
    }
}
