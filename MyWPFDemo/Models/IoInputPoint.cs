using CommunityToolkit.Mvvm.ComponentModel;

namespace MyWPFDemo.Models
{
    // IO 页的一个输入点：只读，值由定时刷新写入
    public partial class IoInputPoint : ObservableObject
    {
        public int Index { get; init; }

        public string Name { get; init; } = "";

        [ObservableProperty]
        private string _value = "—";
    }
}
