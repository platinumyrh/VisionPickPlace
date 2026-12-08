using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Service;
using MyWPFDemo.Vision;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.ViewModels.Test
{
    public partial class VisionCalibViewModel : ObservableObject
    {
        // 仿真设定：这台"虚拟相机"真实的像素当量，程序按它造图但标定时并不知道它
        private const double TrueScale = 0.1;
        private const double WorkpieceDiameterMm = 10.0;

        [ObservableProperty]
        private string _realDiameter = "20.00";

        [ObservableProperty]
        private string _resultText = "";

        [ObservableProperty]
        private BitmapSource? _calibImage;

        [ObservableProperty]
        private BitmapSource? _workImage;

        [RelayCommand]
        private void Run()
        {
            if (!double.TryParse(RealDiameter, out double calibMm) || calibMm <= 0)
            {
                ResultText = "请输入大于 0 的标定圆真实直径（mm）";
                return;
            }

            double calibDiameterPx = calibMm / TrueScale;
            if (calibDiameterPx > 240)
            {
                ResultText = $"直径 {calibMm:F2} mm 在图上要占 {calibDiameterPx:F0} px，超出图像范围，请填小一点的值";
                return;
            }

            // 1) 拍标定板：真实直径已知，按真实当量算出图上该画多大
            using var calibSource = TestImageFactory.CreateTestImage(
                400, 280, 200, 140, (float)(calibDiameterPx / 2), whiteBackground: true);
            var calib = VisionService.Run(calibSource, darkObject: true);

            if (calib.Circle == null)
            {
                ResultText = "标定板里没找到圆";
                calib.Debug.Dispose();
                calib.Binary.Dispose();
                return;
            }

            // 2) 像素当量 = 真实尺寸 ÷ 图上尺寸
            double mmPerPx = calibMm / calib.Circle.Diameter;

            // 3) 拍一个工件，用刚标出的当量把像素换算回毫米，和它的真实值比
            using var workSource = TestImageFactory.CreateTestImage(
                400, 280, 200, 140, (float)(WorkpieceDiameterMm / TrueScale / 2));
            var work = VisionService.Run(workSource);

            CalibImage = calib.Debug.ToBitmapSource();
            calib.Debug.Dispose();
            calib.Binary.Dispose();

            if (work.Circle == null)
            {
                ResultText = "工件里没找到圆";
                work.Debug.Dispose();
                work.Binary.Dispose();
                return;
            }

            WorkImage = work.Debug.ToBitmapSource();
            work.Debug.Dispose();
            work.Binary.Dispose();

            double measuredMm = work.Circle.Diameter * mmPerPx;
            double errorMm = measuredMm - WorkpieceDiameterMm;
            double errorPercent = errorMm / WorkpieceDiameterMm * 100;

            ResultText =
                $"标定圆：真实 {calibMm:F2} mm，图上 {calib.Circle.Diameter:F1} px\n" +
                $"像素当量：{mmPerPx:F5} mm/px\n" +
                $"（仿真设定值 {TrueScale:F5}，标定误差 {mmPerPx - TrueScale:+0.00000;-0.00000}）\n\n" +
                $"工件：真实 {WorkpieceDiameterMm:F2} mm\n" +
                $"图上 {work.Circle.Diameter:F1} px → 换算 {measuredMm:F3} mm\n" +
                $"误差 {errorMm:+0.000;-0.000} mm（{errorPercent:+0.00;-0.00}%）";
        }
    }
}
