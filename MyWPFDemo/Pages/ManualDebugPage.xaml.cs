using System.Windows;
using System.Windows.Controls;
using MyWPFDemo.ViewModels;

namespace MyWPFDemo.Pages
{
    public partial class ManualDebugPage : UserControl
    {
        // 页面是主窗口用 DataTemplate 套进来的，DataContext 要等它进了视觉树才有；
        // 卸载时继承来的 DataContext 会先被清掉，所以在 Loaded 时把引用存下来
        private ManualDebugViewModel? _viewModel;

        public ManualDebugPage()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _viewModel = (ManualDebugViewModel)DataContext;
                _viewModel.ConfirmWrite = text => MessageBox.Show(
                    text, "确认写入轴参数", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
                _viewModel.Start();
            };
            Unloaded += (_, _) =>
            {
                _viewModel?.JogStop();
                _viewModel?.Stop();
            };

            // 点动要按住才动：按下发 VMOVE，松开发 CANCEL。按钮自己会捕获鼠标，所以在按钮外松开也能停下
            JogPlusButton.PreviewMouseLeftButtonDown += (_, _) => _viewModel?.JogStart(1);
            JogMinusButton.PreviewMouseLeftButtonDown += (_, _) => _viewModel?.JogStart(-1);
            JogPlusButton.PreviewMouseLeftButtonUp += (_, _) => _viewModel?.JogStop();
            JogMinusButton.PreviewMouseLeftButtonUp += (_, _) => _viewModel?.JogStop();
            JogPlusButton.MouseLeave += (_, _) => _viewModel?.JogStop();
            JogMinusButton.MouseLeave += (_, _) => _viewModel?.JogStop();
        }
    }
}
