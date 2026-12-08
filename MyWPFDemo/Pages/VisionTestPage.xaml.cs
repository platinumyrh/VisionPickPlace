using System.Windows;
using System.Windows.Controls;
using MyWPFDemo.Vision;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.Pages
{
    public partial class VisionTestPage : UserControl
    {
        public VisionTestPage()
        {
            InitializeComponent();
            RunDetection();
        }

        private void Run_Click(object sender, RoutedEventArgs e)
        {
            RunDetection();
        }

        private void RunDetection()
        {
            // 造图参数：图像 400x300，圆心 (200,150)，半径 60
            using var source = VisionService.CreateTestImage(400, 300, 100, 150, 40);

            var result = VisionService.Run(source);

            DebugImage.Source = result.Debug.ToBitmapSource();
            BinaryImage.Source = result.Binary.ToBitmapSource();
            ResultText.Text = result.Message;

            result.Debug.Dispose();
            result.Binary.Dispose();
        }
    }
}
