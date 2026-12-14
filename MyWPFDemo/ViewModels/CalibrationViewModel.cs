using MyWPFDemo.Models;

namespace MyWPFDemo.ViewModels
{
    // 标定页只负责把两个页签的 ViewModel 装起来；标定结果由九点标定写、视觉对位读
    public class CalibrationViewModel : PageViewModelBase
    {
        public VisionCalibViewModel PixelScale { get; }
        public NinePointViewModel NinePoint { get; }

        public CalibrationViewModel(CalibrationState calibration) : base("标定")
        {
            PixelScale = new VisionCalibViewModel(calibration);
            NinePoint = new NinePointViewModel(calibration);
        }
    }
}
