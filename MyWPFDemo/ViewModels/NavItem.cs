namespace MyWPFDemo.ViewModels
{
    // 导航栏的一项：显示的文字 + 选中后要显示的 ViewModel
    public class NavItem
    {
        public string Title { get; init; } = "";
        public object ViewModel { get; init; } = null!;
    }
}
