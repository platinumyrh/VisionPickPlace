using MyWPFDemo.Models;
using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels
{
    // 标定页负责把三个页签的 ViewModel 装起来；标定结果由九点标定写、视觉对位读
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
