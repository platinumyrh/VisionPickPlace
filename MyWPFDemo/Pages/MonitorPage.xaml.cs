using System.Windows.Controls;
using MyWPFDemo.ViewModels;

namespace MyWPFDemo.Pages
{
    public partial class MonitorPage : UserControl
    {
        // 页面是主窗口用 DataTemplate 套进来的，DataContext 要等它进了视觉树才有；
        // 卸载时继承来的 DataContext 会先被清掉，所以在 Loaded 时把引用存下来
        private MonitorViewModel? _viewModel;

        public MonitorPage()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _viewModel = (MonitorViewModel)DataContext;
                _viewModel.Start();
            };
            Unloaded += (_, _) => _viewModel?.Stop();
        }
    }
}
