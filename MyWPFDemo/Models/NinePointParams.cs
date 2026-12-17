namespace MyWPFDemo.Models
{
    // 九点标定流程参数：独立于设备标定结果 calibration.json 保存到本地配置文件
    public class NinePointParams
    {
        public double OffsetX { get; set; } = 0;
        public double OffsetY { get; set; } = 0;
        public double PlaceZ { get; set; } = -67.8;
        public double LiftZ { get; set; } = 0;
        public double ParkX { get; set; } = 0;
        public double ParkY { get; set; } = 0;
        public double Speed { get; set; } = 200;
        public double MoveTimeoutSeconds { get; set; } = 10;
        public double MaxResidualMm { get; set; } = 0.5;
    }
}
