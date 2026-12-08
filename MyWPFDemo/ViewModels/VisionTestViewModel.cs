using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Service;
using MyWPFDemo.Vision;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.ViewModels
{
    public partial class VisionTestViewModel : ObservableObject
    {
        [ObservableProperty]
        private BitmapSource? _debugImage;

        [ObservableProperty]
        private BitmapSource? _binaryImage;

        [ObservableProperty]
        private string _resultText = "";

        public VisionTestViewModel()
        {
            Run();
        }

        [RelayCommand]
        private void Run()
        {
            // 造图参数：图像 400x300，圆心 (100,150)，半径 40
            using var source = TestImageFactory.CreateTestImage(400, 300, 100, 150, 40);

            var result = VisionService.Run(source);

            DebugImage = result.Debug.ToBitmapSource();
            BinaryImage = result.Binary.ToBitmapSource();
            ResultText = result.Message;

            result.Debug.Dispose();
            result.Binary.Dispose();
        }
    }
}
