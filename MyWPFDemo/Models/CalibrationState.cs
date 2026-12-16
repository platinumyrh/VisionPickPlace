using MyWPFDemo.Service;

namespace MyWPFDemo.Models
{
    // 标定结果：九点标定写 Transform 和网格参数，像素当量标定写 MmPerPx；引导演示读。它不绑定界面，所以不需要可观察
    public class CalibrationState
    {
        public AffineTransform? Transform { get; set; }
        public double GridCenterX { get; set; }
        public double GridCenterY { get; set; }
        public double GridStep { get; set; }

        // 自动九点标定的矩形范围（工件圆心机械坐标 mm），VisionAlign 用它做严格范围拦截
        public double GridXMin { get; set; }
        public double GridXMax { get; set; }
        public double GridYMin { get; set; }
        public double GridYMax { get; set; }

        // 还没标过就是 null，页面据此提示先标定
        public double? MmPerPx { get; set; }
    }
}
