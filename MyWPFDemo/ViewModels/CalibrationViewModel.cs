using MyWPFDemo.Models;
using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels
{
    // 标定页把像素当量与九点标定放在同一页面；标定结果由九点标定写、视觉对位读。
    // 单点验证入口已移除，SinglePoint 及其依赖代码保留供后续调试使用。
    public class CalibrationViewModel : PageViewModelBase
    {
        public VisionCalibViewModel PixelScale { get; }
        public NinePointViewModel NinePoint { get; }
        public SinglePointViewModel SinglePoint { get; }

        public CalibrationViewModel(CalibrationState calibration, UnitySimulationHost unityHost) : base("标定")
        {
            PixelScale = new VisionCalibViewModel(calibration);
            NinePoint = new NinePointViewModel(calibration, unityHost);
            SinglePoint = new SinglePointViewModel(unityHost);
        }
    }
}
