namespace MyWPFDemo.ViewModels.Test
{
    // 只负责把四个页签的 ViewModel 装起来。它们建好之后不再变，所以不用继承 ObservableObject
    public class TestPageViewModel
    {
        public VisionCalibViewModel VisionCalib { get; }
        public MotionViewModel Motion { get; }
        public NinePointViewModel NinePoint { get; }
        public GuideDemoViewModel GuideDemo { get; }

        public TestPageViewModel()
        {
            // 标定结果只有一个实例，标定页写它、演示页读它
            var calibration = new CalibrationState();

            VisionCalib = new VisionCalibViewModel();
            Motion = new MotionViewModel();
            NinePoint = new NinePointViewModel(calibration);
            GuideDemo = new GuideDemoViewModel(calibration);
        }
    }
}
