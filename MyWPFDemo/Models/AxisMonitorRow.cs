using CommunityToolkit.Mvvm.ComponentModel;

namespace MyWPFDemo.Models
{
    // 监控表格里的一行：行数不变，只有格子里的值会变，所以只需要属性通知
    public partial class AxisMonitorRow : ObservableObject
    {
        public int Axis { get; init; }
        public string Name { get; init; } = "";

        [ObservableProperty]
        private string _position = "—";

        [ObservableProperty]
        private string _mpos = "—";

        [ObservableProperty]
        private string _unit = "—";

        [ObservableProperty]
        private string _state = "未连接";

        [ObservableProperty]
        private string _status = "—";

        [ObservableProperty]
        private string _statusText = "—";

        [ObservableProperty]
        private string _enabled = "—";
    }
}
