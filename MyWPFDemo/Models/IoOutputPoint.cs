using CommunityToolkit.Mvvm.ComponentModel;

namespace MyWPFDemo.Models
{
    // IO 页的一个输出点：勾选状态跟着控制器走，用户改动时由命令写回控制器
    public partial class IoOutputPoint : ObservableObject
    {
        public int Index { get; init; }

        public string Name { get; init; } = "";

        [ObservableProperty]
        private bool _isOn;

        public string StatusText => IsOn ? "开" : "关";

        partial void OnIsOnChanged(bool value) => OnPropertyChanged(nameof(StatusText));
    }
}
