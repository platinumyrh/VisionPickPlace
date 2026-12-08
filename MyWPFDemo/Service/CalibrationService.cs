using MyWPFDemo.Vision;
using OpenCvSharp;

namespace MyWPFDemo.Service
{
    public class CalibPoint
    {
        public double PixelX { get; set; }
        public double PixelY { get; set; }
        public double MachineX { get; set; }
        public double MachineY { get; set; }
        public double ResidualMm { get; set; }
    }

    // 仿射变换：机械坐标 = 矩阵 × 像素坐标
    public class AffineTransform
    {
        public double A { get; set; }   // X = A·u + B·v + C
        public double B { get; set; }
        public double C { get; set; }
        public double D { get; set; }   // Y = D·u + E·v + F
        public double E { get; set; }
        public double F { get; set; }

        public (double X, double Y) ToMachine(double u, double v)
        {
            return (A * u + B * v + C, D * u + E * v + F);
        }
    }

    public class CalibrationReport
    {
        public List<CalibPoint> Points { get; } = new();
        public AffineTransform? Transform { get; set; }
        public string Message { get; set; } = "";
    }

    public static class CalibrationService
    {
        private const int AxisX = MotionService.AxisX;
        private const int AxisY = MotionService.AxisY;
        private const float MoveSpeed = 100;

        // 3×3 网格走 9 个点，拍照找圆心，解出"像素 → 机械"的仿射矩阵，再走一个网格外的点验证
        public static async Task<CalibrationReport> RunNinePointAsync(
            double centerX, double centerY, double step,
            Action<string> log, Action<Mat>? onFrame)
        {
            var report = new CalibrationReport();

            if (!MotionService.IsConnected)
            {
                report.Message = "请先到「运动控制」页签连接控制器";
                return report;
            }

            MotionService.SetSpeed(AxisX, MoveSpeed);
            MotionService.SetSpeed(AxisY, MoveSpeed);

            for (int i = 0; i < 9; i++)
            {
                int row = i / 3;
                int col = i % 3;
                double targetX = centerX + (col - 1) * step;
                double targetY = centerY + (row - 1) * step;

                int error = MotionService.MoveAbs(
                    new[] { AxisX, AxisY },
                    new[] { (float)targetX, (float)targetY });
                if (error != 0)
                {
                    report.Message = $"第 {i + 1} 点移动指令失败，错误码 {error}";
                    return report;
                }

                if (!await WaitIdleAsync(AxisX, AxisY))
                {
                    report.Message = $"第 {i + 1} 点等到位超时（超过 10 秒）";
                    return report;
                }

                // 机械坐标以轴实际停在哪为准，不是我们下发的目标值——标定精度取决于轴
                MotionService.GetAxisPos(AxisX, out float actualX);
                MotionService.GetAxisPos(AxisY, out float actualY);

                using var image = SimulatedCamera.Capture(actualX, actualY);
                var vision = VisionService.Run(image, darkObject: true);
                onFrame?.Invoke(vision.Debug);

                if (vision.Circle == null)
                {
                    vision.Debug.Dispose();
                    vision.Binary.Dispose();
                    report.Message = $"第 {i + 1} 点没拍到标定圆，标定中止";
                    return report;
                }

                var point = new CalibPoint
                {
                    PixelX = vision.Circle.CenterX,
                    PixelY = vision.Circle.CenterY,
                    MachineX = actualX,
                    MachineY = actualY
                };
                report.Points.Add(point);

                log($"[{i + 1}/9] 轴 ({actualX:F3}, {actualY:F3}) → 圆心 ({point.PixelX:F1}, {point.PixelY:F1}) px");

                vision.Debug.Dispose();
                vision.Binary.Dispose();
            }

            var transform = Solve(report.Points);
            report.Transform = transform;

            double maxResidual = 0;
            foreach (var p in report.Points)
            {
                var (mx, my) = transform.ToMachine(p.PixelX, p.PixelY);
                p.ResidualMm = Math.Sqrt((mx - p.MachineX) * (mx - p.MachineX) + (my - p.MachineY) * (my - p.MachineY));
                maxResidual = Math.Max(maxResidual, p.ResidualMm);
            }

            // 验证点：故意挑一个不在 3×3 网格上的位置
            double verifyX = centerX + step * 0.4;
            double verifyY = centerY - step * 0.3;
            log($"[验证] 走点 X={verifyX:F1} Y={verifyY:F1}（不在网格上）");

            MotionService.MoveAbs(new[] { AxisX, AxisY }, new[] { (float)verifyX, (float)verifyY });
            await WaitIdleAsync(AxisX, AxisY);
            MotionService.GetAxisPos(AxisX, out float realX);
            MotionService.GetAxisPos(AxisY, out float realY);

            using var verifyImage = SimulatedCamera.Capture(realX, realY);
            var verifyVision = VisionService.Run(verifyImage, darkObject: true);
            onFrame?.Invoke(verifyVision.Debug);

            string verifyText;
            if (verifyVision.Circle == null)
            {
                verifyText = "验证点没拍到标定圆";
            }
            else
            {
                var (calcX, calcY) = transform.ToMachine(verifyVision.Circle.CenterX, verifyVision.Circle.CenterY);
                double verifyError = Math.Sqrt((calcX - realX) * (calcX - realX) + (calcY - realY) * (calcY - realY));
                verifyText =
                    $"轴实际位置  X={realX:F3}  Y={realY:F3}\n" +
                    $"标定算出    X={calcX:F3}  Y={calcY:F3}\n" +
                    $"误差 {verifyError:F3} mm";
            }

            verifyVision.Debug.Dispose();
            verifyVision.Binary.Dispose();

            var residuals = string.Join("  ", report.Points.Select(p => p.ResidualMm.ToString("F3")));

            report.Message =
                "标定完成\n\n" +
                "仿射矩阵（像素 → 机械 mm）：\n" +
                $"  X = {transform.A:F6} × u + {transform.B:F6} × v + {transform.C:F3}\n" +
                $"  Y = {transform.D:F6} × u + {transform.E:F6} × v + {transform.F:F3}\n\n" +
                $"9 个点的残差（mm）：{residuals}\n" +
                $"最大残差：{maxResidual:F3} mm\n\n" +
                "验证点（不在网格上）：\n" + verifyText;

            return report;
        }

        // 最小二乘：对每个点都不要求完全吻合，而是让整体误差最小
        public static AffineTransform Solve(IReadOnlyList<CalibPoint> points)
        {
            var x = SolveLeastSquares(points, p => p.MachineX);
            var y = SolveLeastSquares(points, p => p.MachineY);

            return new AffineTransform { A = x[0], B = x[1], C = x[2], D = y[0], E = y[1], F = y[2] };
        }

        private static double[] SolveLeastSquares(IReadOnlyList<CalibPoint> points, Func<CalibPoint, double> target)
        {
            // 每个点提供一行 [u, v, 1]，正规方程 AᵀA·θ = Aᵀb
            var ata = new double[3, 3];
            var atb = new double[3];

            foreach (var p in points)
            {
                double[] row = { p.PixelX, p.PixelY, 1.0 };
                double t = target(p);

                for (int i = 0; i < 3; i++)
                {
                    atb[i] += row[i] * t;
                    for (int j = 0; j < 3; j++)
                    {
                        ata[i, j] += row[i] * row[j];
                    }
                }
            }

            return Solve3x3(ata, atb);
        }

        private static double[] Solve3x3(double[,] a, double[] b)
        {
            for (int col = 0; col < 3; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < 3; r++)
                {
                    if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
                }

                for (int c = 0; c < 3; c++)
                {
                    (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
                }
                (b[col], b[pivot]) = (b[pivot], b[col]);

                for (int r = col + 1; r < 3; r++)
                {
                    double factor = a[r, col] / a[col, col];
                    for (int c = col; c < 3; c++)
                    {
                        a[r, c] -= factor * a[col, c];
                    }
                    b[r] -= factor * b[col];
                }
            }

            var result = new double[3];
            for (int r = 2; r >= 0; r--)
            {
                double sum = b[r];
                for (int c = r + 1; c < 3; c++)
                {
                    sum -= a[r, c] * result[c];
                }
                result[r] = sum / a[r, r];
            }

            return result;
        }

        public static async Task<bool> WaitIdleAsync(params int[] axes)
        {
            // 指令刚下发时轴还没启动，这时 IDLE 也是 1，所以先等一下再开始轮询
            await Task.Delay(100);

            for (int i = 0; i < 200; i++)
            {
                if (axes.All(MotionService.IsIdle)) return true;
                await Task.Delay(50);
            }

            return false;
        }
    }
}
