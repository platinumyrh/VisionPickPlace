using System.Windows.Media.Imaging;
using MyWPFDemo.Models;
using UnityBridge;

namespace MyWPFDemo.Service
{
    public sealed class ProductionCycleSettings
    {
        public double Speed { get; set; } = 200;
        public double MoveTimeoutSeconds { get; set; } = 10;
        public double PickZ { get; set; } = -67.8;
        public double PlaceZ { get; set; } = -47.8;
        public double LiftZ { get; set; } = 0;
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double StandardDiameterMm { get; set; } = 20;
        public double DiameterToleranceMm { get; set; } = 1;
        public double MinCircularity { get; set; } = 0.8;
        public double ConveyorSpeed { get; set; } = 200;
        public double ClearDistanceMm { get; set; } = 450;
        public double TriggerTimeoutSeconds { get; set; } = 15;
        public double PositionToleranceMm { get; set; } = 0.5;
        public bool ForceNextNg { get; set; }
        public bool SimulateVacuumFailure { get; set; }
    }

    public sealed class ProductionCycleResult
    {
        public bool Success { get; set; }
        public bool Canceled { get; set; }
        public bool IsNg { get; set; }
        public bool IsOk => Success && !IsNg;

        public int Row { get; set; } = -1;
        public int Col { get; set; } = -1;
        public double CellX { get; set; }
        public double CellY { get; set; }

        public double PixelX { get; set; }
        public double PixelY { get; set; }
        public double DiameterPx { get; set; }
        public double Circularity { get; set; }
        public double DiameterMm { get; set; }

        public double MachineX { get; set; }
        public double MachineY { get; set; }
        public bool HasMachineCoordinate { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double PickAxisX { get; set; }
        public double PickAxisY { get; set; }
        public double PlaceAxisX { get; set; }
        public double PlaceAxisY { get; set; }
        public double? ActualPickAxisX { get; set; }
        public double? ActualPickAxisY { get; set; }
        public double? ActualPlaceAxisX { get; set; }
        public double? ActualPlaceAxisY { get; set; }
        public double? ActualPickZ { get; set; }
        public double? ActualPlaceZ { get; set; }

        public double? BeltClearStartMpos { get; set; }
        public double? BeltClearEndMpos { get; set; }
        public double BeltClearDistanceActual { get; set; }

        public uint MarkRequestId { get; set; }
        public uint CaptureRequestId { get; set; }
        public uint PickRequestId { get; set; }
        public uint ReleaseRequestId { get; set; }

        public string Step { get; set; } = "";
        public string Error { get; set; } = "";
        public string NgReason { get; set; } = "";
        public DateTime StartedAt { get; set; }
        public DateTime FinishedAt { get; set; }
    }

    public sealed class ProductionProgress
    {
        public string Step { get; init; } = "";
        public string Detail { get; init; } = "";
        public BitmapSource? Image { get; init; }
        public CircleResult? Circle { get; init; }
        public string VisionMessage { get; init; } = "";
        public double? DiameterMm { get; init; }
        public uint CaptureRequestId { get; init; }
    }

    // 单件自动分拣状态机：送料飞拍 → 停带拍照识别 → OK/NG 判定 → NG 放行或 OK 抓取放料。
    // 坐标口径与九点标定一致：工件圆心机械坐标 = 轴 MPOS + 吸嘴偏移，运动轴目标 = 圆心坐标 − 吸嘴偏移。
    public static class ProductionService
    {
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);
        // 轴到位/停带后等位置链路与 Unity 场景同步完成
        private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan PollDelay = TimeSpan.FromMilliseconds(20);

        private const ushort MessageTypeFlyShot = 1;
        private const ushort MessageTypeCaptureResponse = 2;

        public static void StopAllMotion()
        {
            if (!MotionService.IsConnected) return;

            try
            {
                MotionService.StopAxes(new[] { MotionService.AxisX, MotionService.AxisY, MotionService.AxisZ }, 2);
            }
            catch (Exception)
            {
            }

            try
            {
                MotionService.StopAxis(MotionService.AxisConveyor, 2);
            }
            catch (Exception)
            {
            }
        }

        public static async Task<ProductionCycleResult> RunOneCycleAsync(
            CalibrationState? calibration,
            UnitySimulationHost unityHost,
            ProductionCycleSettings settings,
            int row,
            int col,
            Action<ProductionProgress>? onProgress,
            CancellationToken token)
        {
            var result = new ProductionCycleResult { StartedAt = DateTime.Now };
            string step = "运行前检查";

            void Report(string currentStep, string detail, BitmapSource? image = null, CircleResult? circle = null,
                string visionMessage = "", double? diameterMm = null, uint captureRequestId = 0)
            {
                onProgress?.Invoke(new ProductionProgress
                {
                    Step = currentStep,
                    Detail = detail,
                    Image = image,
                    Circle = circle,
                    VisionMessage = visionMessage,
                    DiameterMm = diameterMm,
                    CaptureRequestId = captureRequestId
                });
            }

            try
            {
                ValidateSettings(settings);
                if (calibration == null)
                    throw new InvalidOperationException("标定状态为空，无法进行生产分拣");
                if (!MotionService.IsConnected)
                    throw new InvalidOperationException("控制器未连接或已断开，请到「实时监控」页检查连接");
                if (!unityHost.IsRunning)
                    throw new InvalidOperationException("Unity 仿真服务未开启，请先在「实时监控」页开启 Unity 仿真");
                if (!unityHost.IsImageConnected)
                    throw new InvalidOperationException("Unity 图像链路未连接，请确认 Unity 已启动并连上 9001");
                if (calibration.Transform == null)
                    throw new InvalidOperationException("缺少九点标定矩阵，请先完成九点标定");
                ValidateTransform(calibration.Transform);
                if (calibration.MmPerPx is not double mmPerPx || !double.IsFinite(mmPerPx) || mmPerPx <= 0)
                    throw new InvalidOperationException("缺少有效的像素当量 MmPerPx，请先完成像素当量标定");
                if (!PalletService.TryValidate(calibration.Pallet, out string palletError))
                    throw new InvalidOperationException(palletError);
                if (!PalletService.TryGetCellCenter(calibration, row, col, out double cellX, out double cellY, out string cellError))
                    throw new InvalidOperationException(cellError);

                token.ThrowIfCancellationRequested();
                CalibrationMotion.EnsureConnected();
                Report(step,
                    $"运行前检查通过：像素当量 {mmPerPx:F6} mm/px，目标料盘格 ({row},{col})=({cellX:F3},{cellY:F3}) mm，" +
                    $"吸嘴偏移=({settings.OffsetX:F3},{settings.OffsetY:F3}) mm");

                if (settings.ForceNextNg)
                {
                    step = "标记下一件 NG";
                    Report(step, "先请求 Unity 把下一件工件缩放为 NG，再启动传送带");
                    var mark = await unityHost.SetNextProductionNgAsync(RequestTimeout, token);
                    token.ThrowIfCancellationRequested();
                    result.MarkRequestId = mark.RequestId;
                    if (!mark.Success)
                    {
                        string ackState = mark.AckReceived
                            ? "Unity 明确拒绝，未启动传送带"
                            : "请求超时/断线未确认，未启动传送带，请查看 Unity 面板";
                        throw new InvalidOperationException($"标记下一件 NG 失败：{mark.Error}；{ackState}");
                    }
                }

                step = "传送带送料并等待飞拍触发";
                long startTicks = DateTime.UtcNow.Ticks;
                var flyShotTcs = new TaskCompletionSource<GrayImageFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnFrame(GrayImageFrame frame)
                {
                    if (frame.MessageType == MessageTypeFlyShot && frame.RequestId == 0 && frame.CaptureTicks >= startTicks)
                        flyShotTcs.TrySetResult(frame);
                }

                unityHost.FrameReceived += OnFrame;
                GrayImageFrame triggered;
                try
                {
                    Report(step, $"传送带以 {settings.ConveyorSpeed:F1} mm/s 正向送料，等待 Unity 飞拍帧（超时 {settings.TriggerTimeoutSeconds:0.#} s）");
                    CalibrationMotion.EnsureConnected();
                    int error = MotionService.SetSpeed(MotionService.AxisConveyor, (float)settings.ConveyorSpeed);
                    if (error != 0) throw new InvalidOperationException($"设置传送带速度失败，错误码 {error}");
                    token.ThrowIfCancellationRequested();
                    error = MotionService.StartJog(MotionService.AxisConveyor, 1);
                    if (error != 0) throw new InvalidOperationException($"启动传送带失败，错误码 {error}");

                    triggered = await WaitForFlyShotAsync(unityHost, flyShotTcs, settings.TriggerTimeoutSeconds, token);
                }
                finally
                {
                    unityHost.FrameReceived -= OnFrame;
                }

                step = "飞拍触发后停止传送带";
                Report(step,
                    $"收到飞拍帧（抓拍时间 {new DateTime(triggered.CaptureTicks, DateTimeKind.Utc).ToLocalTime():HH:mm:ss.fff}，" +
                    $"皮带速度 {triggered.BeltSpeed:F1} mm/s），立即停带并等待停稳");
                await StopConveyorAsync(settings.MoveTimeoutSeconds, step, token);
                await Task.Delay(SettleDelay, token);
                token.ThrowIfCancellationRequested();

                step = "请求 Unity 拍照并识别圆形工件";
                Report(step, "传送带已停稳，发送带 RequestId 的拍照请求并等待同 RequestId 响应图");
                var capture = await unityHost.RequestCaptureAsync(RequestTimeout, token);
                token.ThrowIfCancellationRequested();
                result.CaptureRequestId = capture.RequestId;
                if (!capture.Success || capture.Frame == null)
                    throw new InvalidOperationException($"拍照失败：{capture.Error}；工件仍在传送带");

                var frame = capture.Frame;
                if (capture.RequestId == 0 || frame.RequestId != capture.RequestId)
                {
                    throw new InvalidOperationException(
                        $"拍照响应 RequestId 不匹配：请求 {capture.RequestId}，响应 {frame.RequestId}");
                }
                if (frame.MessageType != MessageTypeCaptureResponse)
                    throw new InvalidOperationException($"收到非拍照响应帧（type={frame.MessageType}），已拒绝");

                if (!CalibrationCapture.TryAnalyze(frame, out CalibrationCaptureResult? analyzed, out string frameError)
                    || analyzed == null)
                {
                    throw new InvalidOperationException($"图像无效：{frameError}；工件仍在传送带");
                }

                if (analyzed.Circle == null)
                {
                    Report(step, "未识别到圆形工件", analyzed.DebugImage, null, analyzed.VisionMessage, null, capture.RequestId);
                    throw new InvalidOperationException($"未识别到圆形工件：{analyzed.VisionMessage}；工件仍在传送带");
                }

                var circle = analyzed.Circle;
                if (!float.IsFinite(circle.CenterX) || !float.IsFinite(circle.CenterY)
                    || !float.IsFinite(circle.Diameter) || !float.IsFinite(circle.Circularity)
                    || circle.Diameter <= 0)
                {
                    Report(step, "识别结果无效", analyzed.DebugImage, circle, analyzed.VisionMessage, null, capture.RequestId);
                    throw new InvalidOperationException("圆心识别结果不是有效数值，停止后续动作");
                }

                double diameterMm = circle.Diameter * mmPerPx;
                result.PixelX = circle.CenterX;
                result.PixelY = circle.CenterY;
                result.DiameterPx = circle.Diameter;
                result.Circularity = circle.Circularity;
                result.DiameterMm = diameterMm;

                step = "判定 OK/NG";
                bool diameterOk = Math.Abs(diameterMm - settings.StandardDiameterMm) <= settings.DiameterToleranceMm;
                bool shapeOk = circle.Circularity >= settings.MinCircularity;
                bool isOk = diameterOk && shapeOk;
                string judgeText =
                    $"圆心 ({circle.CenterX:F1}, {circle.CenterY:F1}) px；直径 {circle.Diameter:F1} px = {diameterMm:F2} mm" +
                    $"（标准 {settings.StandardDiameterMm:F2}±{settings.DiameterToleranceMm:F2} mm）；" +
                    $"圆度 {circle.Circularity:F3}（阈值 {settings.MinCircularity:F3}）→ {(isOk ? "OK" : "NG")}";
                Report(step, judgeText, analyzed.DebugImage, circle, analyzed.VisionMessage, diameterMm, capture.RequestId);

                if (!isOk)
                {
                    result.IsNg = true;
                    var reasons = new List<string>();
                    if (!diameterOk)
                    {
                        reasons.Add(
                            $"直径 {diameterMm:F2} mm 超出 {settings.StandardDiameterMm - settings.DiameterToleranceMm:F2}~" +
                            $"{settings.StandardDiameterMm + settings.DiameterToleranceMm:F2} mm");
                    }
                    if (!shapeOk)
                        reasons.Add($"圆度 {circle.Circularity:F3} 低于阈值 {settings.MinCircularity:F3}");
                    result.NgReason = string.Join("；", reasons);

                    step = "NG 记录并放行（不抓取）";
                    Report(step, $"判定 NG：{result.NgReason}；不抓取、不占料盘，传送带放行 {settings.ClearDistanceMm:F1} mm");
                    await PassNgAsync(settings, result, token);

                    step = "NG 放行完成";
                    result.Success = true;
                    result.Step = step;
                    Report(step,
                        $"NG 已放行：{result.NgReason}；传送带实际位移 {result.BeltClearDistanceActual:F1} mm，未抓取、未占料盘");
                    return result;
                }

                step = "九点矩阵换算机械坐标并应用吸嘴偏移";
                var (machineX, machineY) = calibration.Transform.ToMachine(circle.CenterX, circle.CenterY);
                if (!double.IsFinite(machineX) || !double.IsFinite(machineY))
                    throw new InvalidOperationException($"像素圆心换算机械坐标无效：X={machineX}, Y={machineY}");

                result.Row = row;
                result.Col = col;
                result.CellX = cellX;
                result.CellY = cellY;
                result.MachineX = machineX;
                result.MachineY = machineY;
                result.HasMachineCoordinate = true;
                result.OffsetX = settings.OffsetX;
                result.OffsetY = settings.OffsetY;
                result.PickAxisX = machineX - settings.OffsetX;
                result.PickAxisY = machineY - settings.OffsetY;
                result.PlaceAxisX = cellX - settings.OffsetX;
                result.PlaceAxisY = cellY - settings.OffsetY;
                if (!double.IsFinite(result.PickAxisX) || !double.IsFinite(result.PickAxisY)
                    || !double.IsFinite(result.PlaceAxisX) || !double.IsFinite(result.PlaceAxisY))
                {
                    throw new InvalidOperationException("抓取或放料轴目标坐标计算结果无效");
                }

                Report(step,
                    $"圆心机械坐标=({machineX:F3}, {machineY:F3}) mm；吸嘴偏移=({settings.OffsetX:F3}, {settings.OffsetY:F3}) mm；" +
                    $"抓取轴目标=({result.PickAxisX:F3}, {result.PickAxisY:F3}) mm；" +
                    $"料盘格 ({row},{col}) 中心=({cellX:F3}, {cellY:F3}) mm，放料轴目标=({result.PlaceAxisX:F3}, {result.PlaceAxisY:F3}) mm");

                step = "Z 抬升到安全高度（抓取前）";
                Report(step, $"Z 轴抬升到 {settings.LiftZ:F3} mm");
                await MoveZVerifiedAsync(settings.LiftZ, settings, step, token);

                step = "XY 移动到抓取点上方";
                Report(step, $"X/Y 插补到抓取轴目标 ({result.PickAxisX:F3}, {result.PickAxisY:F3}) mm");
                var pickActual = await MoveXyVerifiedAsync(result.PickAxisX, result.PickAxisY, settings, step, token);
                result.ActualPickAxisX = pickActual.X;
                result.ActualPickAxisY = pickActual.Y;

                step = "Z 下降到抓取高度";
                Report(step, $"Z 轴下降到抓取高度 {settings.PickZ:F3} mm");
                result.ActualPickZ = await MoveZVerifiedAsync(settings.PickZ, settings, step, token);
                await Task.Delay(SettleDelay, token);
                token.ThrowIfCancellationRequested();

                step = "开启真空并检查仿真吸取结果";
                Report(step, "请求 Unity 吸取抓取点附近的传送带工件并检查真空模拟结果");
                var pick = await unityHost.PickProductionWorkpieceAsync(
                    RequestTimeout, settings.SimulateVacuumFailure, token);
                token.ThrowIfCancellationRequested();
                result.PickRequestId = pick.RequestId;
                if (!pick.Success)
                {
                    string state = pick.AckReceived
                        ? "Unity 明确报告吸取失败，工件留在传送带"
                        : "吸取请求超时/断线未确认，请查看 Unity 面板确认工件与真空状态";
                    throw new InvalidOperationException($"真空吸取检查失败：{pick.Error}；{state}");
                }
                Report(step, $"吸取成功（RequestId={pick.RequestId}），仿真真空=开");

                step = "Z 抬升到安全高度（吸取后）";
                Report(step, $"Z 轴抬升到 {settings.LiftZ:F3} mm");
                await MoveZVerifiedAsync(settings.LiftZ, settings, step, token);

                step = "XY 移动到料盘目标格上方";
                Report(step,
                    $"X/Y 插补到放料轴目标 ({result.PlaceAxisX:F3}, {result.PlaceAxisY:F3}) mm，对应格位 ({row},{col})");
                var placeActual = await MoveXyVerifiedAsync(result.PlaceAxisX, result.PlaceAxisY, settings, step, token);
                result.ActualPlaceAxisX = placeActual.X;
                result.ActualPlaceAxisY = placeActual.Y;

                step = "Z 下降到放料高度";
                Report(step, $"Z 轴下降到放料高度 {settings.PlaceZ:F3} mm");
                result.ActualPlaceZ = await MoveZVerifiedAsync(settings.PlaceZ, settings, step, token);
                await Task.Delay(SettleDelay, token);
                token.ThrowIfCancellationRequested();

                step = "释放工件到料盘格";
                Report(step, "请求 Unity 关闭真空并释放工件");
                var release = await unityHost.ReleaseProductionWorkpieceAsync(RequestTimeout, token);
                token.ThrowIfCancellationRequested();
                result.ReleaseRequestId = release.RequestId;
                if (!release.Success)
                {
                    string state = release.AckReceived
                        ? "Unity 明确报告释放失败，工件仍在吸嘴"
                        : "释放请求超时/断线未确认，请查看 Unity 面板确认工件状态";
                    throw new InvalidOperationException($"释放工件失败：{release.Error}；{state}");
                }
                Report(step, $"释放成功（RequestId={release.RequestId}），仿真真空=关");

                step = "Z 抬升到安全高度（放料后）";
                Report(step, $"Z 轴抬升到 {settings.LiftZ:F3} mm");
                await MoveZVerifiedAsync(settings.LiftZ, settings, step, token);

                step = "单件分拣完成";
                result.Success = true;
                result.Step = step;
                Report(step, $"OK 工件已放入料盘格 ({row},{col}) = ({cellX:F3}, {cellY:F3}) mm");
                return result;
            }
            catch (OperationCanceledException)
            {
                StopAllMotion();
                result.Success = false;
                result.Canceled = true;
                result.Step = step;
                result.Error = $"已取消「{step}」；已发送 X/Y/Z 与传送带停止";
                Report("已取消", result.Error);
                return result;
            }
            catch (Exception e)
            {
                StopAllMotion();
                result.Success = false;
                result.Canceled = false;
                result.Step = step;
                result.Error = $"「{step}」失败：{e.Message}；已发送 X/Y/Z 与传送带停止";
                Report("失败", result.Error);
                return result;
            }
            finally
            {
                result.FinishedAt = DateTime.Now;
            }
        }

        private static void ValidateSettings(ProductionCycleSettings s)
        {
            if (!double.IsFinite(s.Speed) || s.Speed <= 0)
                throw new InvalidOperationException("参数「速度」必须大于 0");
            if (!double.IsFinite(s.MoveTimeoutSeconds) || s.MoveTimeoutSeconds <= 0 || s.MoveTimeoutSeconds > 600)
                throw new InvalidOperationException("参数「到位超时」必须在 0~600 秒之间");
            if (!double.IsFinite(s.PickZ) || !double.IsFinite(s.PlaceZ) || !double.IsFinite(s.LiftZ))
                throw new InvalidOperationException("Z 高度参数必须是有效数字");
            if (s.LiftZ <= s.PickZ || s.LiftZ <= s.PlaceZ)
                throw new InvalidOperationException("参数「Z 抬升高度」必须大于抓取高度和放料高度（Z 正方向向上）");
            if (!double.IsFinite(s.OffsetX) || !double.IsFinite(s.OffsetY))
                throw new InvalidOperationException("吸嘴偏移必须是有效数字");
            if (!double.IsFinite(s.StandardDiameterMm) || s.StandardDiameterMm <= 0)
                throw new InvalidOperationException("参数「标准直径」必须大于 0 mm");
            if (!double.IsFinite(s.DiameterToleranceMm) || s.DiameterToleranceMm < 0)
                throw new InvalidOperationException("参数「直径公差」不能小于 0");
            if (!double.IsFinite(s.MinCircularity) || s.MinCircularity <= 0 || s.MinCircularity > 1)
                throw new InvalidOperationException("参数「最小圆度」必须在 0~1 之间");
            if (!double.IsFinite(s.ConveyorSpeed) || s.ConveyorSpeed <= 0)
                throw new InvalidOperationException("参数「传送带速度」必须大于 0 mm/s");
            if (!double.IsFinite(s.ClearDistanceMm) || s.ClearDistanceMm <= 0)
                throw new InvalidOperationException("参数「NG 放行距离」必须大于 0 mm");
            if (!double.IsFinite(s.TriggerTimeoutSeconds) || s.TriggerTimeoutSeconds <= 0 || s.TriggerTimeoutSeconds > 600)
                throw new InvalidOperationException("参数「飞拍触发超时」必须在 0~600 秒之间");
            if (!double.IsFinite(s.PositionToleranceMm) || s.PositionToleranceMm <= 0)
                throw new InvalidOperationException("参数「到位允许偏差」必须大于 0 mm");
        }

        private static void ValidateTransform(AffineTransform transform)
        {
            if (!double.IsFinite(transform.A) || !double.IsFinite(transform.B) || !double.IsFinite(transform.C)
                || !double.IsFinite(transform.D) || !double.IsFinite(transform.E) || !double.IsFinite(transform.F))
            {
                throw new InvalidOperationException("九点标定矩阵包含无效数值（NaN/Infinity），请重新标定");
            }
        }

        private static async Task<GrayImageFrame> WaitForFlyShotAsync(
            UnitySimulationHost unityHost,
            TaskCompletionSource<GrayImageFrame> flyShotTcs,
            double timeoutSeconds,
            CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                CalibrationMotion.EnsureConnected();
                if (!unityHost.IsRunning)
                    throw new InvalidOperationException("Unity 仿真服务已停止，等待飞拍触发中止");
                if (!unityHost.IsImageConnected)
                    throw new InvalidOperationException("Unity 图像链路已断开，等待飞拍触发中止");

                if (flyShotTcs.Task.IsCompletedSuccessfully)
                    return await flyShotTcs.Task;

                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException($"等待传送带飞拍触发超时（{timeoutSeconds:0.#} 秒）");

                await Task.Delay(PollDelay, token);
            }
        }

        private static async Task StopConveyorAsync(double timeoutSeconds, string step, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CalibrationMotion.EnsureConnected();
            int error = MotionService.StopAxis(MotionService.AxisConveyor, 2);
            if (error != 0)
                throw new InvalidOperationException($"停止传送带指令失败，错误码 {error}");

            await CalibrationMotion.WaitIdleAsync(new[] { MotionService.AxisConveyor }, timeoutSeconds, step, token);
        }

        private static async Task PassNgAsync(
            ProductionCycleSettings settings, ProductionCycleResult result, CancellationToken token)
        {
            CalibrationMotion.EnsureConnected();
            int error = MotionService.GetMpos(MotionService.AxisConveyor, out float startReading);
            if (error != 0)
                throw new InvalidOperationException($"读取传送带 MPOS 失败，错误码 {error}");
            if (!float.IsFinite(startReading))
                throw new InvalidOperationException("传送带起始 MPOS 不是有效数值");
            double startMpos = startReading;
            result.BeltClearStartMpos = startMpos;

            error = MotionService.SetSpeed(MotionService.AxisConveyor, (float)settings.ConveyorSpeed);
            if (error != 0)
                throw new InvalidOperationException($"设置传送带速度失败，错误码 {error}");
            token.ThrowIfCancellationRequested();
            error = MotionService.StartJog(MotionService.AxisConveyor, 1);
            if (error != 0)
                throw new InvalidOperationException($"启动传送带放行失败，错误码 {error}");

            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(settings.MoveTimeoutSeconds);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                CalibrationMotion.EnsureConnected();
                error = MotionService.GetMpos(MotionService.AxisConveyor, out float reading);
                if (error != 0)
                    throw new InvalidOperationException($"读取传送带 MPOS 失败，错误码 {error}");
                if (!float.IsFinite(reading))
                    throw new InvalidOperationException("传送带 MPOS 不是有效数值");

                double moved = Math.Abs(reading - startMpos);
                if (moved >= settings.ClearDistanceMm) break;
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException(
                        $"NG 放行等待传送带走满 {settings.ClearDistanceMm:F1} mm 超时（{settings.MoveTimeoutSeconds:0.#} 秒），当前位移 {moved:F1} mm");
                }
                await Task.Delay(PollDelay, token);
            }

            await StopConveyorAsync(settings.MoveTimeoutSeconds, "停止传送带（NG 放行）", token);
            token.ThrowIfCancellationRequested();
            CalibrationMotion.EnsureConnected();
            error = MotionService.GetMpos(MotionService.AxisConveyor, out float finalReading);
            if (error != 0)
                throw new InvalidOperationException($"停止后读取传送带 MPOS 失败，错误码 {error}");
            result.BeltClearEndMpos = finalReading;
            result.BeltClearDistanceActual = Math.Abs(finalReading - startMpos);
            if (result.BeltClearDistanceActual + 0.5 < settings.ClearDistanceMm)
            {
                throw new InvalidOperationException(
                    $"NG 放行距离不足：目标 {settings.ClearDistanceMm:F1} mm，实际 {result.BeltClearDistanceActual:F1} mm");
            }
        }

        private static async Task<double> MoveZVerifiedAsync(
            double target, ProductionCycleSettings settings, string step, CancellationToken token)
        {
            await CalibrationMotion.MoveZAsync(target, settings.Speed, settings.MoveTimeoutSeconds, step, token);
            await Task.Delay(SettleDelay, token);
            token.ThrowIfCancellationRequested();
            CalibrationMotion.EnsureConnected();
            int error = MotionService.GetMpos(MotionService.AxisZ, out float actual);
            if (error != 0)
                throw new InvalidOperationException($"{step} 后读取 Z 轴 MPOS 失败，错误码 {error}");
            if (!float.IsFinite(actual) || Math.Abs(actual - target) > settings.PositionToleranceMm)
            {
                throw new InvalidOperationException(
                    $"{step} 后 Z 轴到位偏差超限：目标 {target:F3} mm，实际 MPOS {actual:F3} mm，允许偏差 {settings.PositionToleranceMm:F2} mm");
            }
            return actual;
        }

        private static async Task<(double X, double Y)> MoveXyVerifiedAsync(
            double targetX, double targetY, ProductionCycleSettings settings, string step, CancellationToken token)
        {
            await CalibrationMotion.MoveXyAsync(
                targetX, targetY, settings.Speed, settings.MoveTimeoutSeconds, step, token);
            await Task.Delay(SettleDelay, token);
            token.ThrowIfCancellationRequested();
            var (actualX, actualY) = CalibrationMotion.ReadMposXyOrThrow();
            if (!double.IsFinite(actualX) || !double.IsFinite(actualY)
                || Math.Abs(actualX - targetX) > settings.PositionToleranceMm
                || Math.Abs(actualY - targetY) > settings.PositionToleranceMm)
            {
                throw new InvalidOperationException(
                    $"{step} 后 XY 到位偏差超限：目标轴 X={targetX:F3}, Y={targetY:F3}，实际 MPOS X={actualX:F3}, Y={actualY:F3}，" +
                    $"允许偏差 {settings.PositionToleranceMm:F2} mm");
            }
            return (actualX, actualY);
        }
    }
}
