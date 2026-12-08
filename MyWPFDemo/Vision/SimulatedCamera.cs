using OpenCvSharp;

namespace MyWPFDemo.Vision
{
    /// <summary>
    /// 仿真相机：一台固定在机架上、装歪了的相机。
    /// 里面的常量是"真实世界"的设定，标定程序不允许读它们，只能通过 Capture 拿到图像。
    /// </summary>
    public static class SimulatedCamera
    {
        public const int Width = 800;
        public const int Height = 600;

        private const double MmPerPx = 0.2;        // 真实像素当量
        private const double RotationDeg = 8.0;    // 相机相对机械轴装歪的角度
        private const double ViewCenterX = 200.0;  // 视野中心对应的机械坐标
        private const double ViewCenterY = 150.0;
        private const float BoardRadiusPx = 20;    // 标定板上那个圆在图上的半径

        // 吸嘴（标定板）此刻在机械坐标 (axisX, axisY)，相机拍一张图
        public static Mat Capture(double axisX, double axisY)
        {
            var (u, v) = MachineToPixel(axisX, axisY);

            return TestImageFactory.CreateTestImage(Width, Height, (float)u, (float)v, BoardRadiusPx, whiteBackground: true);
        }

        // 机械坐标 → 像素坐标：先平移到视野中心，再旋转，再按像素当量缩放
        private static (double U, double V) MachineToPixel(double axisX, double axisY)
        {
            double rad = RotationDeg * Math.PI / 180.0;
            double dx = axisX - ViewCenterX;
            double dy = axisY - ViewCenterY;
            double pxPerMm = 1.0 / MmPerPx;

            double u = Width / 2.0 + pxPerMm * (Math.Cos(rad) * dx - Math.Sin(rad) * dy);
            double v = Height / 2.0 + pxPerMm * (Math.Sin(rad) * dx + Math.Cos(rad) * dy);

            return (u, v);
        }
    }
}
