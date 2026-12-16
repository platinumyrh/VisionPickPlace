using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using OpenCvSharp.WpfExtensions;
using UnityBridge;

namespace MyWPFDemo.ViewModels
{
    // 单点验证闭环：吸嘴携带标定工件 → 移动并记录 MPOS → 放件、移开吸嘴并拍照识别 → 返回记录点吸起。
    // 只做验证，不读写 CalibrationState / calibration.json，不生成也不覆盖九点变换矩阵。
    public partial class SinglePointViewModel : ObservableObject
    {
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);
        // 轴到位后再等一小段时间，让 9000 位置链路把最终 MPOS 和 Unity 场景位置同步完成
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);

        private readonly UnitySimulationHost _unityHost;
        private readonly DispatcherTimer _timer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };

        private CancellationTokenSource? _operationCts;
        private bool _isNozzleParked;
        private string _currentStep = "准备";
        private uint _startRequestId;
        private uint _lastCaptureRequestId;
        private double _recordedAxisX;
        private double _recordedAxisY;
        private double _recordedOffsetX;
        private double _recordedOffsetY;
        private double _recordedCenterX;
        private double _recordedCenterY;
        private int _sequence;

        [ObservableProperty]
        private string _mposText = "X=—  Y=—  Z=—";

        [ObservableProperty]
        private string _liveCenterText = "工件圆心（当前 MPOS + 偏移）：—";

        [ObservableProperty]
        private string _flowStateText = "未开始标定";

        [ObservableProperty]
        private string _workpieceStateText = "无标定工件（尚未开始）";

        [ObservableProperty]
        private string _axisStateText = "控制器未连接";

        [ObservableProperty]
        private string _currentPointText = "尚未记录当前点机械坐标";

        [ObservableProperty]
        private string _requestIdText = "开始标定 RequestId：—；最近拍照 RequestId：—";

        [ObservableProperty]
        private string _recordText = "尚未记录机械坐标";

        [ObservableProperty]
        private string _requestStatus = "请先点「开始标定」，由 Unity 在吸嘴挂载点生成标定工件";

        [ObservableProperty]
        private string _imageLinkStatus = "图像链路：未监听";

        [ObservableProperty]
        private BitmapSource? _captureImage;

        [ObservableProperty]
        private string _resultText = "尚无可显示的图像";

        [ObservableProperty]
        private string _targetXText = "162";

        [ObservableProperty]
        private string _targetYText = "-555.6";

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
        private bool _isBusy;

        [ObservableProperty]
        private bool _hasCalibrationStarted;

        [ObservableProperty]
        private bool _hasWorkpieceOnNozzle;

        [ObservableProperty]
        private bool _hasPlacedWorkpiece;

        [ObservableProperty]
        private bool _hasRecordedPoint;

        [ObservableProperty]
        private bool _isPointCaptured;

        public ObservableCollection<SinglePointRecord> Records { get; } = new();

        public bool CanStartCalibration => !IsBusy;

        public bool CanMoveAndRecord => !IsBusy && HasCalibrationStarted && HasWorkpieceOnNozzle && !HasPlacedWorkpiece;

        public bool CanPlaceAndCapture => !IsBusy && HasCalibrationStarted && HasRecordedPoint
            && (HasWorkpieceOnNozzle || (HasPlacedWorkpiece && !IsPointCaptured));

        public bool CanReturnAndPick => !IsBusy && HasPlacedWorkpiece;

        public bool CanCancel => IsBusy;

        public SinglePointViewModel(UnitySimulationHost unityHost)
        {
            _unityHost = unityHost;
            _timer.Tick += (_, _) => RefreshMpos();

            _unityHost.ImageStatusChanged += message =>
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null) dispatcher.Invoke(() => ImageLinkStatus = message);
            };
        }

        public void Start()
        {
            RefreshMpos();
            _timer.Start();
        }

        public void Stop()
        {
            _timer.Stop();
        }

        partial void OnIsBusyChanged(bool value) => NotifyWorkflowCommands();

        partial void OnHasCalibrationStartedChanged(bool value) => NotifyWorkflowCommands();

        partial void OnHasWorkpieceOnNozzleChanged(bool value) => NotifyWorkflowCommands();

        partial void OnHasPlacedWorkpieceChanged(bool value) => NotifyWorkflowCommands();

        partial void OnHasRecordedPointChanged(bool value) => NotifyWorkflowCommands();

        partial void OnIsPointCapturedChanged(bool value) => NotifyWorkflowCommands();

        private void NotifyWorkflowCommands()
        {
            OnPropertyChanged(nameof(CanStartCalibration));
            OnPropertyChanged(nameof(CanMoveAndRecord));
            OnPropertyChanged(nameof(CanPlaceAndCapture));
            OnPropertyChanged(nameof(CanReturnAndPick));
            OnPropertyChanged(nameof(CanCancel));
            StartCalibrationCommand.NotifyCanExecuteChanged();
            MoveAndRecordCommand.NotifyCanExecuteChanged();
            PlaceAndCaptureCommand.NotifyCanExecuteChanged();
            ReturnAndPickCommand.NotifyCanExecuteChanged();
            CancelOperationCommand.NotifyCanExecuteChanged();
        }

        private void RefreshMpos()
        {
            if (!MotionService.IsConnected)
            {
                MposText = "X=—  Y=—  Z=—（控制器未连接）";
                LiveCenterText = "工件圆心（当前 MPOS + 偏移）：—";
                return;
            }

            int errorX = MotionService.GetMpos(MotionService.AxisX, out float x);
            int errorY = MotionService.GetMpos(MotionService.AxisY, out float y);
            int errorZ = MotionService.GetMpos(MotionService.AxisZ, out float z);
            if (errorX != 0 || errorY != 0 || errorZ != 0)
            {
                MposText = $"MPOS 读取失败：X 错误码 {errorX}，Y 错误码 {errorY}，Z 错误码 {errorZ}";
                LiveCenterText = "工件圆心（当前 MPOS + 偏移）：—";
                return;
            }

            MposText = $"X={x:F3} mm   Y={y:F3} mm   Z={z:F3} mm";
            if (TryParseNumber(OffsetXText, "偏移 X", out double offsetX, out _)
                && TryParseNumber(OffsetYText, "偏移 Y", out double offsetY, out _))
            {
                LiveCenterText = $"工件圆心（当前 MPOS + 偏移）：X={x + offsetX:F3} mm  Y={y + offsetY:F3} mm";
            }
            else
            {
                LiveCenterText = "工件圆心（当前 MPOS + 偏移）：偏移参数无效";
            }
        }

        [RelayCommand(CanExecute = nameof(CanStartCalibration))]
        private async Task StartCalibrationAsync()
        {
            var cts = BeginOperation();
            _currentStep = "开始标定";
            RequestStatus = "正在请求 Unity 在吸嘴挂载点生成并挂载标定工件…";

            try
            {
                var result = await _unityHost.StartCalibrationAsync(RequestTimeout, cts.Token);
                ThrowIfCanceled(cts.Token);

                if (!result.Success)
                {
                    if (result.AckReceived)
                    {
                        RequestStatus = $"{result.Error}；工件状态：{WorkpieceStateText}（原有状态未改变）";
                        FlowStateText = "开始标定失败，原有状态未改变";
                    }
                    else
                    {
                        HasCalibrationStarted = false;
                        HasWorkpieceOnNozzle = false;
                        HasPlacedWorkpiece = false;
                        HasRecordedPoint = false;
                        IsPointCaptured = false;
                        _isNozzleParked = false;
                        WorkpieceStateText = "状态未确认（开始标定请求超时/断线/取消，请查看 Unity 面板）";
                        FlowStateText = "开始标定未确认，流程已停止；请确认现场后重新开始标定";
                        RequestStatus = $"{result.Error}；工件状态：{WorkpieceStateText}";
                    }
                    return;
                }

                _startRequestId = result.RequestId;
                _lastCaptureRequestId = 0;
                UpdateRequestIdText();

                HasCalibrationStarted = true;
                HasWorkpieceOnNozzle = true;
                HasPlacedWorkpiece = false;
                HasRecordedPoint = false;
                IsPointCaptured = false;
                _isNozzleParked = false;
                WorkpieceStateText = "标定工件在吸嘴上（随 X/Y/Z 移动）";
                AxisStateText = MotionService.IsConnected ? "轴已停止（尚未执行自动移动）" : "控制器未连接";
                CurrentPointText = "尚未记录当前点机械坐标";
                FlowStateText = "步骤1完成：标定工件已由吸嘴携带；请设置目标点后点「移动并记录 MPOS」";
                RequestStatus = $"开始标定成功（RequestId={result.RequestId}）：Unity 已在吸嘴挂载点{(result.Reused ? "复用" : "生成并挂载")}标定工件";
            }
            catch (Exception e)
            {
                HandleOperationError(e);
            }
            finally
            {
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanMoveAndRecord))]
        private async Task MoveAndRecordAsync()
        {
            if (!TryReadSettings(out WorkflowSettings settings, out string paramError))
            {
                FlowStateText = "参数错误，未执行动作";
                RequestStatus = paramError;
                return;
            }

            var cts = BeginOperation();
            try
            {
                _currentStep = "移动到标定位置并记录 MPOS";
                await MoveZAsync(settings.LiftZ, settings, "Z 抬升到抬升高度", cts.Token);
                await MoveXyAsync(settings.TargetX, settings.TargetY, settings, "XY 移动到标定位置", cts.Token);
                await Task.Delay(SettleDelay, cts.Token);

                if (!MotionService.IsConnected) throw new InvalidOperationException("控制器已断开，无法读取 MPOS");
                int errorX = MotionService.GetMpos(MotionService.AxisX, out float axisX);
                int errorY = MotionService.GetMpos(MotionService.AxisY, out float axisY);
                if (errorX != 0 || errorY != 0)
                    throw new InvalidOperationException($"读取 MPOS 失败（X 错误码 {errorX}，Y 错误码 {errorY}）");

                double centerX = axisX + settings.OffsetX;
                double centerY = axisY + settings.OffsetY;
                _recordedAxisX = axisX;
                _recordedAxisY = axisY;
                _recordedOffsetX = settings.OffsetX;
                _recordedOffsetY = settings.OffsetY;
                _recordedCenterX = centerX;
                _recordedCenterY = centerY;
                _isNozzleParked = false;

                HasRecordedPoint = true;
                IsPointCaptured = false;
                CurrentPointText =
                    $"轴 MPOS=({axisX:F3}, {axisY:F3})；偏移=({settings.OffsetX:F3}, {settings.OffsetY:F3}) → " +
                    $"工件圆心机械坐标=({centerX:F3}, {centerY:F3}) mm";
                RecordText =
                    $"已记录当前点：轴 MPOS X={axisX:F3} Y={axisY:F3}，偏移 X={settings.OffsetX:F3} Y={settings.OffsetY:F3}，" +
                    $"工件圆心 X={centerX:F3} Y={centerY:F3} mm（时间 {DateTime.Now:HH:mm:ss}）";
                WorkpieceStateText = "标定工件在吸嘴上（随 X/Y/Z 移动）";
                AxisStateText = "X/Y/Z 已到位停止";
                FlowStateText = "步骤2-3完成：已移动到位并记录当前点 MPOS；下一步点「放下工件并拍照」";
                RequestStatus = "移动并记录完成。下一步将 Z 下降到放件高度、释放工件、抬起并移出视野后拍照";
            }
            catch (Exception e)
            {
                HandleOperationError(e);
            }
            finally
            {
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanPlaceAndCapture))]
        private async Task PlaceAndCaptureAsync()
        {
            if (!TryReadSettings(out WorkflowSettings settings, out string paramError))
            {
                FlowStateText = "参数错误，未执行动作";
                RequestStatus = paramError;
                return;
            }

            var cts = BeginOperation();
            try
            {
                _currentStep = "放下工件并拍照";

                if (!HasPlacedWorkpiece)
                {
                    if (!HasWorkpieceOnNozzle)
                    {
                        RequestStatus = "标定工件当前不在吸嘴上，无法放置";
                        FlowStateText = "流程状态异常，未执行动作";
                        return;
                    }

                    await MoveZAsync(settings.PlaceZ, settings, "Z 下降到放件高度", cts.Token);
                    await Task.Delay(SettleDelay, cts.Token);
                    ThrowIfCanceled(cts.Token);

                    RequestStatus = "正在请求 Unity 释放标定工件…";
                    var place = await _unityHost.ReleaseCalibrationWorkpieceAsync(RequestTimeout, cts.Token);
                    ThrowIfCanceled(cts.Token);

                    if (!place.Success)
                    {
                        StopCalibrationMotion();
                        if (place.AckReceived)
                        {
                            AxisStateText = "已发送 X/Y/Z 停止（放件被拒绝），Z 在放件高度附近";
                            WorkpieceStateText = "标定工件仍在吸嘴（Unity 明确报告未释放）";
                            FlowStateText = "放件失败，流程停止；请检查参数/Unity 状态后重试";
                        }
                        else
                        {
                            AxisStateText = "已发送 X/Y/Z 停止（放件请求未确认）";
                            WorkpieceStateText = "状态未确认（放件请求超时/断线，可能仍在吸嘴或已放置，请查看 Unity 面板）";
                            FlowStateText = "放件请求未确认，流程停止；请先确认工件状态再继续";
                        }
                        RequestStatus = $"{place.Error}；工件状态：{WorkpieceStateText}；轴状态：{AxisStateText}";
                        return;
                    }

                    HasWorkpieceOnNozzle = false;
                    HasPlacedWorkpiece = true;
                    _isNozzleParked = false;
                    WorkpieceStateText = "标定工件已释放到传送带（保持静止）";
                    AxisStateText = "Z 停在放件高度（释放完成）";
                    RequestStatus = $"放件成功（RequestId={place.RequestId}）：工件已脱离吸嘴，正在抬升并移出相机视野…";
                }
                else
                {
                    RequestStatus = "标定工件已在传送带，跳过放件；正在准备移出相机视野并重试拍照…";
                }

                if (!_isNozzleParked)
                {
                    await MoveZAsync(settings.LiftZ, settings, "Z 抬升到抬升高度", cts.Token);
                    await MoveXyAsync(settings.ParkX, settings.ParkY, settings, "XY 移出工业相机视野", cts.Token);
                    _isNozzleParked = true;
                }

                await Task.Delay(SettleDelay, cts.Token);
                ThrowIfCanceled(cts.Token);
                AxisStateText = "X/Y/Z 已到位停止（吸嘴已移出视野）";
                WorkpieceStateText = "标定工件在传送带上（静止）";

                RequestStatus = "正在发送带 RequestId 的拍照请求，等待 Unity 返回同一 RequestId 的图像…";
                var capture = await _unityHost.RequestCaptureAsync(RequestTimeout, cts.Token);
                ThrowIfCanceled(cts.Token);
                _lastCaptureRequestId = capture.RequestId;
                UpdateRequestIdText();

                if (!capture.Success)
                {
                    StopCalibrationMotion();
                    AxisStateText = "已停止（吸嘴在移出位置）";
                    WorkpieceStateText = "标定工件在传送带上（静止）";
                    FlowStateText = "拍照请求失败：工件仍在传送带；可再次点「放下工件并拍照」重试拍照，或点「返回并吸起」";
                    RequestStatus = $"{capture.Error}；工件状态：{WorkpieceStateText}；轴状态：{AxisStateText}";
                    return;
                }

                var point = new PointSnapshot(
                    _recordedAxisX, _recordedAxisY, _recordedOffsetX, _recordedOffsetY, _recordedCenterX, _recordedCenterY);
                bool recognized = ShowResponse(capture.Frame!, point, out string visionMessage);
                if (recognized)
                {
                    IsPointCaptured = true;
                    WorkpieceStateText = "标定工件在传送带上（静止）";
                    AxisStateText = "已停止（吸嘴在移出位置）";
                    FlowStateText = "步骤8完成：已记录当前点 MPOS、像素圆心与识别结果；下一步点「返回并吸起」";
                    RequestStatus = $"拍照完成（RequestId={capture.RequestId}）：{visionMessage}；下一步返回该点吸起工件";
                }
                else
                {
                    IsPointCaptured = false;
                    WorkpieceStateText = "标定工件在传送带上（静止）";
                    AxisStateText = "已停止（吸嘴在移出位置）";
                    FlowStateText = "拍照已响应但识别未成功：工件仍在传送带，可重试拍照或返回吸起";
                    RequestStatus = $"拍照请求 RequestId={capture.RequestId} 已响应，但{visionMessage}；可再次点「放下工件并拍照」只重试拍照";
                }
            }
            catch (Exception e)
            {
                HandleOperationError(e);
            }
            finally
            {
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanReturnAndPick))]
        private async Task ReturnAndPickAsync()
        {
            if (!TryReadSettings(out WorkflowSettings settings, out string paramError))
            {
                FlowStateText = "参数错误，未执行动作";
                RequestStatus = paramError;
                return;
            }

            var cts = BeginOperation();
            try
            {
                _currentStep = "返回记录点并吸起工件";

                await MoveZAsync(settings.LiftZ, settings, "Z 抬升到抬升高度", cts.Token);
                await MoveXyAsync(_recordedAxisX, _recordedAxisY, settings, "XY 返回记录的标定点", cts.Token);
                await MoveZAsync(settings.PlaceZ, settings, "Z 下降到放件高度", cts.Token);
                await Task.Delay(SettleDelay, cts.Token);
                ThrowIfCanceled(cts.Token);

                RequestStatus = "正在请求 Unity 重新吸起标定工件并挂回吸嘴…";
                var pick = await _unityHost.PickCalibrationWorkpieceAsync(RequestTimeout, cts.Token);
                ThrowIfCanceled(cts.Token);

                if (!pick.Success)
                {
                    StopCalibrationMotion();
                    if (pick.AckReceived)
                    {
                        AxisStateText = "已发送 X/Y/Z 停止（吸起被拒绝），Z 在放件高度附近";
                        WorkpieceStateText = "标定工件仍在传送带上（Unity 明确报告未吸起）";
                        FlowStateText = "吸起失败，流程停止；检查后可重试「返回并吸起」";
                    }
                    else
                    {
                        AxisStateText = "已发送 X/Y/Z 停止（吸起请求未确认）";
                        WorkpieceStateText = "状态未确认（吸起请求超时/断线，可能仍在传送带或已挂回吸嘴，请查看 Unity 面板）";
                        FlowStateText = "吸起请求未确认，流程停止；请先确认工件状态";
                    }
                    RequestStatus = $"{pick.Error}；工件状态：{WorkpieceStateText}；轴状态：{AxisStateText}";
                    return;
                }

                HasPlacedWorkpiece = false;
                HasWorkpieceOnNozzle = true;
                HasRecordedPoint = false;
                IsPointCaptured = false;
                _isNozzleParked = false;
                WorkpieceStateText = "标定工件已吸起并挂在吸嘴（随 X/Y/Z 移动）";
                RequestStatus = $"吸起成功（RequestId={pick.RequestId}）：工件已挂回吸嘴，正在抬升 Z…";

                await MoveZAsync(settings.LiftZ, settings, "Z 抬升到抬升高度", cts.Token);
                AxisStateText = "X/Y/Z 已到位停止（吸嘴在记录点上方抬升高度）";
                FlowStateText = "步骤9完成：已返回记录点并吸起工件；可设置新目标点继续「移动并记录 MPOS」";
                RequestStatus = $"吸起完成（RequestId={pick.RequestId}）：已回到记录点并重新吸起标定工件；上一点：{CurrentPointText}";
            }
            catch (Exception e)
            {
                HandleOperationError(e);
            }
            finally
            {
                EndOperation(cts);
            }
        }

        [RelayCommand(CanExecute = nameof(CanCancel))]
        private void CancelOperation()
        {
            StopCalibrationMotion();
            AxisStateText = "已发送 X/Y/Z 停止（用户取消）";
            RequestStatus = "正在取消当前操作并停止轴…";
            _operationCts?.Cancel();
        }

        private CancellationTokenSource BeginOperation()
        {
            var cts = new CancellationTokenSource();
            _operationCts = cts;
            IsBusy = true;
            return cts;
        }

        private void EndOperation(CancellationTokenSource cts)
        {
            if (ReferenceEquals(_operationCts, cts)) _operationCts = null;
            cts.Dispose();
            IsBusy = false;
        }

        private void HandleOperationError(Exception e)
        {
            StopCalibrationMotion();
            if (e is OperationCanceledException)
            {
                AxisStateText = "已发送 X/Y/Z 停止（用户取消）";
                FlowStateText = "流程已取消并停止当前动作；请检查工件与轴状态后再继续";
                RequestStatus = $"已取消「{_currentStep}」：已发送 X/Y/Z 停止；工件状态：{WorkpieceStateText}；轴状态：{AxisStateText}";
            }
            else
            {
                AxisStateText = "已发送 X/Y/Z 停止（动作失败）";
                FlowStateText = "流程失败并已停止；请检查工件与轴状态后再继续";
                RequestStatus = $"「{_currentStep}」失败：{e.Message}；工件状态：{WorkpieceStateText}；轴状态：{AxisStateText}";
            }
        }

        private static void StopCalibrationMotion() => CalibrationMotion.StopAll();

        private static void ThrowIfCanceled(CancellationToken token) => CalibrationMotion.ThrowIfCanceled(token);

        private async Task MoveZAsync(double target, WorkflowSettings settings, string step, CancellationToken token)
        {
            _currentStep = step;
            AxisStateText = $"{step}：Z 轴运动中…";
            RequestStatus = $"{step}（目标 Z={target:F3} mm）…";
            await CalibrationMotion.MoveZAsync(target, settings.Speed, settings.MoveTimeoutSeconds, step, token);
            AxisStateText = $"{step}：Z 轴已到位停止";
        }

        private async Task MoveXyAsync(double targetX, double targetY, WorkflowSettings settings, string step, CancellationToken token)
        {
            _currentStep = step;
            AxisStateText = $"{step}：X/Y 轴运动中…";
            RequestStatus = $"{step}（目标 X={targetX:F3} mm，Y={targetY:F3} mm）…";
            await CalibrationMotion.MoveXyAsync(targetX, targetY, settings.Speed, settings.MoveTimeoutSeconds, step, token);
            AxisStateText = $"{step}：X/Y 轴已到位停止";
        }

        private bool TryReadSettings(out WorkflowSettings settings, out string error)
        {
            settings = default!;
            if (!TryParseNumber(TargetXText, "标定位置轴 X", out double targetX, out error)
                || !TryParseNumber(TargetYText, "标定位置轴 Y", out double targetY, out error)
                || !TryParseNumber(OffsetXText, "吸嘴偏移 X", out double offsetX, out error)
                || !TryParseNumber(OffsetYText, "吸嘴偏移 Y", out double offsetY, out error)
                || !TryParseNumber(PlaceZText, "Z 放件高度", out double placeZ, out error)
                || !TryParseNumber(LiftZText, "Z 抬升高度", out double liftZ, out error)
                || !TryParseNumber(ParkXText, "移出视野 X", out double parkX, out error)
                || !TryParseNumber(ParkYText, "移出视野 Y", out double parkY, out error)
                || !TryParseNumber(SpeedText, "速度", out double speed, out error)
                || !TryParseNumber(MoveTimeoutText, "到位超时", out double moveTimeout, out error))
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

            settings = new WorkflowSettings(targetX, targetY, offsetX, offsetY, placeZ, liftZ, parkX, parkY, speed, moveTimeout);
            error = "";
            return true;
        }

        private static bool TryParseNumber(string text, string label, out double value, out string error)
        {
            if (!double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value)
                || !double.IsFinite(value))
            {
                value = 0;
                error = $"参数「{label}」不是有效数字";
                return false;
            }
            error = "";
            return true;
        }

        private void UpdateRequestIdText()
        {
            string start = _startRequestId == 0 ? "—" : _startRequestId.ToString();
            string capture = _lastCaptureRequestId == 0 ? "—" : _lastCaptureRequestId.ToString();
            RequestIdText = $"开始标定 RequestId：{start}；最近拍照 RequestId：{capture}";
        }

        private bool ShowResponse(GrayImageFrame frame, PointSnapshot point, out string message)
        {
            var capturedAt = new DateTime(frame.CaptureTicks, DateTimeKind.Utc).ToLocalTime();
            string info =
                $"RequestId：{frame.RequestId}\n" +
                $"记录轴 MPOS：X={point.AxisX:F3} mm  Y={point.AxisY:F3} mm\n" +
                $"吸嘴偏移：X={point.OffsetX:F3} mm  Y={point.OffsetY:F3} mm\n" +
                $"工件圆心机械坐标（MPOS+偏移）：X={point.CenterX:F3} mm  Y={point.CenterY:F3} mm\n" +
                $"抓拍时间：{capturedAt:HH:mm:ss.fff}，皮带速度 {frame.BeltSpeed:F1} mm/s\n" +
                $"图像：{frame.Width}×{frame.Height} Mono8";

            if (!CalibrationCapture.TryAnalyze(frame, out CalibrationCaptureResult? analyzed, out string error)
                || analyzed == null)
            {
                ResultText = info + "\n图像无效：" + error;
                message = $"图像无效：{error}";
                return false;
            }

            CaptureImage = analyzed.DebugImage;

            if (analyzed.Circle == null)
            {
                ResultText = info + "\n未识别到圆形工件：" + analyzed.VisionMessage;
                message = $"未识别到圆形工件：{analyzed.VisionMessage}";
                return false;
            }

            var circle = analyzed.Circle;
            ResultText =
                info +
                $"\n圆心像素：({circle.CenterX:F1}, {circle.CenterY:F1}) px" +
                $"\n直径：{circle.Diameter:F1} px，圆度：{circle.Circularity:F3}";

            _sequence++;
            Records.Insert(0, new SinglePointRecord
            {
                Index = _sequence,
                RequestId = frame.RequestId,
                AxisX = point.AxisX,
                AxisY = point.AxisY,
                OffsetX = point.OffsetX,
                OffsetY = point.OffsetY,
                MachineX = point.CenterX,
                MachineY = point.CenterY,
                PixelX = circle.CenterX,
                PixelY = circle.CenterY,
                DiameterPx = circle.Diameter,
                Circularity = circle.Circularity,
                CapturedAt = capturedAt
            });

            message = "已识别圆形工件并保存记录";
            return true;
        }

        private sealed record WorkflowSettings(
            double TargetX, double TargetY,
            double OffsetX, double OffsetY,
            double PlaceZ, double LiftZ,
            double ParkX, double ParkY,
            double Speed, double MoveTimeoutSeconds);

        private sealed record PointSnapshot(
            double AxisX, double AxisY,
            double OffsetX, double OffsetY,
            double CenterX, double CenterY);
    }
}
