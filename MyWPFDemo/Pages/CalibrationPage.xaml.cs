using System.Windows.Controls;
using Microsoft.Win32;
using MyWPFDemo.ViewModels;

namespace MyWPFDemo.Pages
{
    public partial class CalibrationPage : UserControl
    {
        // 页面是主窗口用 DataTemplate 套进来的，DataContext 要等它进了视觉树才有；
        // 卸载时继承来的 DataContext 会先被清掉，所以在 Loaded 时把引用存下来
        private CalibrationViewModel? _viewModel;

        public CalibrationPage()
        {
            InitializeComponent();

            Loaded += (_, _) =>
            {
                _viewModel = (CalibrationViewModel)DataContext;
                _viewModel.PixelScale.PickImagePath = () =>
                {
                    var dialog = new OpenFileDialog
                    {
                        Title = "选择 Unity 保存的标定图片",
                        Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|所有文件|*.*"
                    };

                    return dialog.ShowDialog() == true ? dialog.FileName : null;
                };
                _viewModel.NinePoint.Start();
                _viewModel.SinglePoint.Start();
            };
            Unloaded += (_, _) =>
            {
                _viewModel?.NinePoint.Stop();
                _viewModel?.SinglePoint.Stop();
            };
        }
    }
}
