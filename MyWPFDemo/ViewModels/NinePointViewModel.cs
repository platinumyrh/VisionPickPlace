using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.ViewModels
{
    public partial class NinePointViewModel : ObservableObject
    {
        private readonly CalibrationState _calibration;

        [ObservableProperty]
        private string _centerX = "200";

        [ObservableProperty]
        private string _centerY = "150";

        [ObservableProperty]
        private string _step = "40";

        [ObservableProperty]
        private string _calibText = "";

        [ObservableProperty]
        private BitmapSource? _boardImage;

        [ObservableProperty]
        private bool _isRunning;

        public bool CanRun => !IsRunning;

        public NinePointViewModel(CalibrationState calibration)
        {
            _calibration = calibration;
        }

        partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(CanRun));

        [RelayCommand]
        private async Task RunAsync()
        {
            if (!double.TryParse(CenterX, out double centerX) ||
                !double.TryParse(CenterY, out double centerY) ||
                !double.TryParse(Step, out double step) || step <= 0)
            {
                CalibText = "网格中心 X、Y 和步距都要填数字，步距要大于 0";
                return;
            }

            IsRunning = true;
            CalibText = "";

            try
            {
                var report = await CalibrationService.RunNinePointAsync(
                    centerX, centerY, step,
                    line => CalibText += line + "\n",
                    mat => BoardImage = mat.ToBitmapSource());

                CalibText += "\n" + report.Message;

                if (report.Transform != null)
                {
                    _calibration.Transform = report.Transform;
                    _calibration.GridCenterX = centerX;
                    _calibration.GridCenterY = centerY;
                    _calibration.GridStep = step;

                    // 标定成功才落盘；失败时保留上一次的结果
                    CalibrationStore.Save(_calibration);
                }
            }
            finally
            {
                IsRunning = false;
            }
        }
    }
}
