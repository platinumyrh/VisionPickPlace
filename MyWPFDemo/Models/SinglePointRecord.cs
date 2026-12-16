namespace MyWPFDemo.Models
{
    // 单点验证的一次成功采集：记录吸嘴轴 MPOS、偏移换算后的工件圆心机械坐标与对应响应图像识别结果
    public class SinglePointRecord
    {
        public int Index { get; init; }
        public uint RequestId { get; init; }
        public double AxisX { get; init; }
        public double AxisY { get; init; }
        public double OffsetX { get; init; }
        public double OffsetY { get; init; }
        public double MachineX { get; init; }
        public double MachineY { get; init; }
        public float PixelX { get; init; }
        public float PixelY { get; init; }
        public float DiameterPx { get; init; }
        public float Circularity { get; init; }
        public DateTime CapturedAt { get; init; }
    }
}
