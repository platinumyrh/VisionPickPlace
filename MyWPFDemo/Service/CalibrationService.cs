namespace MyWPFDemo.Service
{
    public class CalibPoint
    {
        public int Index { get; set; }
        public uint RequestId { get; set; }
        public double PixelX { get; set; }
        public double PixelY { get; set; }
        public double MachineX { get; set; }
        public double MachineY { get; set; }
        public double DiameterPx { get; set; }
        public double Circularity { get; set; }
        public DateTime CapturedAt { get; set; }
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

    public static class CalibrationService
    {
        // 九组 (u,v) ↔ (X,Y) 最小二乘拟合仿射矩阵；数据不足、非有限值或点分布退化时返回失败
        public static bool TrySolveAffine(IReadOnlyList<CalibPoint> points, out AffineTransform? transform, out string error)
        {
            transform = null;
            if (points.Count < 3)
            {
                error = $"数据点不足：当前 {points.Count} 个，至少需要 3 个不共线点";
                return false;
            }

            double minU = double.MaxValue, maxU = double.MinValue;
            double minV = double.MaxValue, maxV = double.MinValue;
            foreach (var p in points)
            {
                if (!IsFinite(p.PixelX) || !IsFinite(p.PixelY) || !IsFinite(p.MachineX) || !IsFinite(p.MachineY))
                {
                    error = "标定点数据包含无效数值（NaN/Infinity）";
                    return false;
                }
                minU = Math.Min(minU, p.PixelX);
                maxU = Math.Max(maxU, p.PixelX);
                minV = Math.Min(minV, p.PixelY);
                maxV = Math.Max(maxV, p.PixelY);
            }

            double rangeU = maxU - minU;
            double rangeV = maxV - minV;
            if (rangeU <= 1e-9 || rangeV <= 1e-9)
            {
                error = "点分布退化：像素坐标在 U 或 V 方向没有有效跨度";
                return false;
            }

            // 先归一化像素坐标再解正规方程，避免大像素值造成矩阵条件数变差
            double u0 = (minU + maxU) / 2.0;
            double v0 = (minV + maxV) / 2.0;
            double scale = Math.Max(rangeU, rangeV);

            var ata = new double[3, 3];
            var atbX = new double[3];
            var atbY = new double[3];
            foreach (var p in points)
            {
                double un = (p.PixelX - u0) / scale;
                double vn = (p.PixelY - v0) / scale;
                double[] row = { un, vn, 1.0 };
                for (int i = 0; i < 3; i++)
                {
                    atbX[i] += row[i] * p.MachineX;
                    atbY[i] += row[i] * p.MachineY;
                    for (int j = 0; j < 3; j++)
                    {
                        ata[i, j] += row[i] * row[j];
                    }
                }
            }

            if (!Solve3x3(ata, atbX, out double[] x) || !Solve3x3(ata, atbY, out double[] y))
            {
                error = "点分布退化：无法求解仿射矩阵（点共线或重合）";
                return false;
            }

            double a = x[0] / scale;
            double b = x[1] / scale;
            double c = x[2] - (x[0] * u0 + x[1] * v0) / scale;
            double d = y[0] / scale;
            double e = y[1] / scale;
            double f = y[2] - (y[0] * u0 + y[1] * v0) / scale;

            double det = a * e - b * d;
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c) || !IsFinite(d) || !IsFinite(e) || !IsFinite(f)
                || Math.Abs(det) <= 1e-12)
            {
                error = "点分布退化：仿射矩阵奇异";
                return false;
            }

            transform = new AffineTransform { A = a, B = b, C = c, D = d, E = e, F = f };
            error = "";
            return true;
        }

        public static double ComputeResidualMm(AffineTransform transform, CalibPoint point)
        {
            var (mx, my) = transform.ToMachine(point.PixelX, point.PixelY);
            double dx = mx - point.MachineX;
            double dy = my - point.MachineY;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static bool Solve3x3(double[,] source, double[] b, out double[] result)
        {
            result = new double[3];
            var a = (double[,])source.Clone();
            var rhs = (double[])b.Clone();

            for (int col = 0; col < 3; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < 3; r++)
                {
                    if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
                }

                if (Math.Abs(a[pivot, col]) < 1e-9) return false;

                if (pivot != col)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
                    }
                    (rhs[col], rhs[pivot]) = (rhs[pivot], rhs[col]);
                }

                for (int r = col + 1; r < 3; r++)
                {
                    double factor = a[r, col] / a[col, col];
                    for (int c = col; c < 3; c++)
                    {
                        a[r, c] -= factor * a[col, c];
                    }
                    rhs[r] -= factor * rhs[col];
                }
            }

            for (int r = 2; r >= 0; r--)
            {
                double sum = rhs[r];
                for (int c = r + 1; c < 3; c++)
                {
                    sum -= a[r, c] * result[c];
                }
                result[r] = sum / a[r, r];
            }

            return true;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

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
