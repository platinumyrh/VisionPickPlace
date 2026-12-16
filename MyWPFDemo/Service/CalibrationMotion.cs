namespace MyWPFDemo.Service
{
    // 标定流程共用的运动与 MPOS 读取封装，单点验证和自动九点走同一套动作口径
    public static class CalibrationMotion
    {
        public static void StopAll()
        {
            if (!MotionService.IsConnected) return;

            try
            {
                MotionService.StopAxes(new[] { MotionService.AxisX, MotionService.AxisY, MotionService.AxisZ });
            }
            catch (Exception)
            {
            }
        }

        public static void ThrowIfCanceled(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
        }

        public static void EnsureConnected()
        {
            if (!MotionService.IsConnected)
                throw new InvalidOperationException("控制器未连接或已断开，请到「手动调试」页检查连接");
        }

        public static (double X, double Y) ReadMposXyOrThrow()
        {
            EnsureConnected();
            int errorX = MotionService.GetMpos(MotionService.AxisX, out float axisX);
            int errorY = MotionService.GetMpos(MotionService.AxisY, out float axisY);
            if (errorX != 0 || errorY != 0)
                throw new InvalidOperationException($"读取 MPOS 失败（X 错误码 {errorX}，Y 错误码 {errorY}）");

            return (axisX, axisY);
        }

        public static async Task MoveZAsync(double target, double speed, double timeoutSeconds, string step, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureConnected();

            int error = MotionService.SetSpeed(MotionService.AxisZ, (float)speed);
            if (error != 0) throw new InvalidOperationException($"设置 Z 轴速度失败，错误码 {error}");

            error = MotionService.MoveAbs(new[] { MotionService.AxisZ }, new[] { (float)target });
            if (error != 0) throw new InvalidOperationException($"Z 轴运动指令失败，错误码 {error}");

            await WaitIdleAsync(new[] { MotionService.AxisZ }, timeoutSeconds, step, token);
        }

        public static async Task MoveXyAsync(double targetX, double targetY, double speed, double timeoutSeconds, string step, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureConnected();

            int error = MotionService.SetSpeed(MotionService.AxisX, (float)speed);
            if (error != 0) throw new InvalidOperationException($"设置 X 轴速度失败，错误码 {error}");
            error = MotionService.SetSpeed(MotionService.AxisY, (float)speed);
            if (error != 0) throw new InvalidOperationException($"设置 Y 轴速度失败，错误码 {error}");

            error = MotionService.MoveAbs(
                new[] { MotionService.AxisX, MotionService.AxisY },
                new[] { (float)targetX, (float)targetY });
            if (error != 0) throw new InvalidOperationException($"X/Y 插补指令失败，错误码 {error}");

            await WaitIdleAsync(new[] { MotionService.AxisX, MotionService.AxisY }, timeoutSeconds, step, token);
        }

        public static async Task WaitIdleAsync(int[] axes, double timeoutSeconds, string step, CancellationToken token)
        {
            // 指令刚下发时轴还没启动，这时 IDLE 也可能为真，所以先等一下再轮询
            await Task.Delay(100, token);
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);

            while (true)
            {
                token.ThrowIfCancellationRequested();
                EnsureConnected();

                bool allIdle = true;
                foreach (int axis in axes)
                {
                    int error = MotionService.GetIdle(axis, out bool idle);
                    if (error != 0) throw new InvalidOperationException($"读取轴 {axis} 到位状态失败，错误码 {error}");
                    if (!idle) allIdle = false;
                }

                if (allIdle) return;
                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException($"{step} 等待轴到位超时（{timeoutSeconds:0.#} 秒）");

                await Task.Delay(50, token);
            }
        }
    }
}
