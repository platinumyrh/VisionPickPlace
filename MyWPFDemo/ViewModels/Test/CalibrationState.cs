using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels.Test
{
    // 九点标定写、引导演示读的一份标定结果。它不绑定界面，所以不需要可观察
    public class CalibrationState
    {
        public AffineTransform? Transform { get; set; }
        public double GridCenterX { get; set; }
        public double GridCenterY { get; set; }
        public double GridStep { get; set; }
    }
}
