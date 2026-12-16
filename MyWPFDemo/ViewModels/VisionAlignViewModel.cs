using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using MyWPFDemo.Vision;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.ViewModels
{
    public partial class VisionAlignViewModel : PageViewModelBase
    {
        private const float MoveSpeed = 100;

        private readonly CalibrationState _calibration;
        private bool _busy;

        [ObservableProperty]
        private string _demoText = "";

        [ObservableProperty]
        private BitmapSource? _demoImage;

        public VisionAlignViewModel(CalibrationState calibration) : base("视觉对位")
        {
            _calibration = calibration;
        }

        // 视图把鼠标位置换算成图像像素坐标后传进来，所以这里不建命令
        public async Task MoveToPixelAsync(double u, double v)
        {
            if (_busy) return;

            if (_calibration.Transform == null)
            {
                DemoText = "还没有标定矩阵，请先到「标定」页的「九点标定」页签跑一次标定";
                return;
            }

            if (!MotionService.IsConnected)
            {
                DemoText = "请先到「手动调试」页连接控制器";
                return;
            }

            var (targetX, targetY) = _calibration.Transform.ToMachine(u, v);

            // 超出标定覆盖的机械范围，矩阵就是在外推，误差不可控，直接拦下
            double minX, maxX, minY, maxY;
            if (_calibration.GridXMax > _calibration.GridXMin && _calibration.GridYMax > _calibration.GridYMin)
            {
                minX = _calibration.GridXMin;
                maxX = _calibration.GridXMax;
                minY = _calibration.GridYMin;
                maxY = _calibration.GridYMax;
            }
            else
            {
                minX = _calibration.GridCenterX - _calibration.GridStep;
                maxX = _calibration.GridCenterX + _calibration.GridStep;
                minY = _calibration.GridCenterY - _calibration.GridStep;
                maxY = _calibration.GridCenterY + _calibration.GridStep;
            }

            if (targetX < minX || targetX > maxX || targetY < minY || targetY > maxY)
            {
                DemoText =
                    $"目标点超出标定覆盖范围，已拦截\n\n" +
                    $"点的像素坐标 ({u:F1}, {v:F1})\n" +
                    $"换算机械坐标 X={targetX:F3}  Y={targetY:F3}\n" +
                    $"允许范围 X {minX:F0} ~ {maxX:F0}，Y {minY:F0} ~ {maxY:F0}";
                return;
            }

            _busy = true;
            try
            {
                MotionService.SetSpeed(MotionService.AxisX, MoveSpeed);
                MotionService.SetSpeed(MotionService.AxisY, MoveSpeed);

                int error = MotionService.MoveAbs(
                    new[] { MotionService.AxisX, MotionService.AxisY },
                    new[] { (float)targetX, (float)targetY });
                if (error != 0)
                {
                    DemoText = $"移动指令失败，错误码 {error}";
                    return;
                }

                if (!await CalibrationService.WaitIdleAsync(MotionService.AxisX, MotionService.AxisY))
                {
                    DemoText = "等到位超时（超过 10 秒）";
                    return;
                }

                MotionService.GetAxisPos(MotionService.AxisX, out float actualX);
                MotionService.GetAxisPos(MotionService.AxisY, out float actualY);

                using var image = SimulatedCamera.Capture(actualX, actualY);
                var vision = VisionService.Run(image, darkObject: true);

                Cv2.Circle(image, (int)u, (int)v, 26, new Scalar(0, 255, 0), 2, LineTypes.AntiAlias);
                Cv2.Circle(image, (int)u, (int)v, 5, new Scalar(0, 255, 0), -1, LineTypes.AntiAlias);

                if (vision.Circle == null)
                {
                    DemoImage = image.ToBitmapSource();
                    DemoText = "移动完成，但没拍到标定圆";
                }
                else
                {
                    float centerU = vision.Circle.CenterX;
                    float centerV = vision.Circle.CenterY;
                    Cv2.Circle(image, (int)centerU, (int)centerV, 20, new Scalar(255, 0, 0), 2, LineTypes.AntiAlias);
                    Cv2.Circle(image, (int)centerU, (int)centerV, 3, new Scalar(255, 0, 0), -1, LineTypes.AntiAlias);

                    DemoImage = image.ToBitmapSource();

                    var (calcX, calcY) = _calibration.Transform.ToMachine(centerU, centerV);
                    double errorPx = Math.Sqrt((centerU - u) * (centerU - u) + (centerV - v) * (centerV - v));
                    double errorMm = Math.Sqrt((calcX - targetX) * (calcX - targetX) + (calcY - targetY) * (calcY - targetY));

                    DemoText =
                        $"目标像素 ({u:F1}, {v:F1}) → 机械 X={targetX:F3}  Y={targetY:F3}\n" +
                        $"轴实际位置 X={actualX:F3}  Y={actualY:F3}\n" +
                        $"拍照找到圆心 ({centerU:F1}, {centerV:F1}) px\n\n" +
                        $"偏差 {errorPx:F2} px  /  {errorMm:F3} mm";
                }

                vision.Debug.Dispose();
                vision.Binary.Dispose();
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
