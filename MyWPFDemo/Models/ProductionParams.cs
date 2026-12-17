namespace MyWPFDemo.Models
{
    // 当前生产流程参数：独立于设备标定结果 calibration.json 保存到本地配置文件
    public class ProductionParams
    {
        public double OffsetX { get; set; } = 0;
        public double OffsetY { get; set; } = 0;
        public double PickZ { get; set; } = -67.8;
        public double PlaceZ { get; set; } = -47.8;
        public double LiftZ { get; set; } = 0;
        public double Speed { get; set; } = 200;
        public double MoveTimeoutSeconds { get; set; } = 10;
        public double StandardDiameterMm { get; set; } = 20;
        public double DiameterToleranceMm { get; set; } = 1;
        public double MinCircularity { get; set; } = 0.8;
        public double ConveyorSpeed { get; set; } = 200;
        public double ClearDistanceMm { get; set; } = 450;
        public double TriggerTimeoutSeconds { get; set; } = 15;
        public double PositionToleranceMm { get; set; } = 0.5;
    }
}
