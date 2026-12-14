using System.Windows.Controls;
using Microsoft.Win32;
using MyWPFDemo.ViewModels;

namespace MyWPFDemo.Pages
{
    public partial class CalibrationPage : UserControl
    {
        public CalibrationPage()
        {
            InitializeComponent();

            // 页面是主窗口用 DataTemplate 套进来的，DataContext 要等它进了视觉树才有
            Loaded += (_, _) =>
            {
                var viewModel = (CalibrationViewModel)DataContext;
                viewModel.PixelScale.PickImagePath = () =>
                {
                    var dialog = new OpenFileDialog
                    {
                        Title = "选择 Unity 保存的标定图片",
                        Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|所有文件|*.*"
                    };

                    return dialog.ShowDialog() == true ? dialog.FileName : null;
                };
            };
        }
    }
}
