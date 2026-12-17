using CommunityToolkit.Mvvm.ComponentModel;

namespace MyWPFDemo.Models
{
    // 九点标定表的一行：运行前先显示规划目标，采集后逐步填入实际 MPOS、图像圆心与残差
    public partial class NinePointPointRow : ObservableObject
    {
        public int Index { get; init; }
        public double TargetX { get; init; }
        public double TargetY { get; init; }

        [ObservableProperty]
        private double? _axisX;

        [ObservableProperty]
        private double? _axisY;

        [ObservableProperty]
        private double? _machineX;

        [ObservableProperty]
        private double? _machineY;

        [ObservableProperty]
        private double? _pixelX;

        [ObservableProperty]
        private double? _pixelY;

        [ObservableProperty]
        private double? _diameterPx;

        [ObservableProperty]
        private double? _circularity;

        [ObservableProperty]
        private uint? _requestId;

        [ObservableProperty]
        private DateTime? _capturedAt;

        [ObservableProperty]
        private double? _residualMm;

        [ObservableProperty]
        private string _status = "待采集";
    }
}
