using System.Windows.Controls;
using System.Windows.Input;
using MyWPFDemo.ViewModels.Test;
using MyWPFDemo.Vision;

namespace MyWPFDemo.Pages
{
    public partial class TestPage : UserControl
    {
        // 页面是主窗口用 DataTemplate 套进来的，DataContext 要等它进了视觉树才有；
        // 卸载时继承来的 DataContext 会先被清掉，所以在 Loaded 时把引用存下来
        private TestPageViewModel? _viewModel;

        public TestPage()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _viewModel = (TestPageViewModel)DataContext;
                _viewModel.Motion.Start();
            };
            Unloaded += (_, _) => _viewModel?.Motion.Stop();
        }

        // 命令传不了坐标，所以这里只负责把鼠标位置换算成图像像素坐标，剩下的交给 ViewModel
        private async void DemoArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Stretch="Uniform" 时图像按比例缩放并居中显示
            System.Windows.Point p = e.GetPosition(DemoArea);
            double scale = Math.Min(DemoArea.Width / SimulatedCamera.Width, DemoArea.Height / SimulatedCamera.Height);
            double offsetX = (DemoArea.Width - SimulatedCamera.Width * scale) / 2;
            double offsetY = (DemoArea.Height - SimulatedCamera.Height * scale) / 2;
            double u = (p.X - offsetX) / scale;
            double v = (p.Y - offsetY) / scale;

            await _viewModel!.GuideDemo.MoveToPixelAsync(u, v);
        }
    }
}
