using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Models;
using MyWPFDemo.Service;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.ViewModels
{
    public partial class VisionCalibViewModel : ObservableObject
    {
        private readonly CalibrationState _calibration;

        private Mat? _source;
        private string _fileName = "";
        private string _loadError = "";
        private string _detectError = "";
        private CircleResult? _circle;

        [ObservableProperty]
        private string _realDiameter = "20.00";

        [ObservableProperty]
        private BitmapSource? _sourceImage;

        [ObservableProperty]
        private string _resultText = "请先选择一张 Unity 保存的标定图片";

        [ObservableProperty]
        private string _savedText = "";

        // 标定板一般是白底黑圆；Unity 场景里反过来就取消勾选，二值化方向反了会把背景当成圆
        [ObservableProperty]
        private bool _isDarkObject = true;

        // 选图对话框由页面提供，视图模型只拿路径
        public Func<string?>? PickImagePath { get; set; }

        public bool CanSave => TryGetMmPerPx(out _);

        public VisionCalibViewModel(CalibrationState calibration)
        {
            _calibration = calibration;
            SavedText = DescribeSaved();
        }

        partial void OnRealDiameterChanged(string value) => UpdateResult();

        partial void OnIsDarkObjectChanged(bool value) => Detect();

        [RelayCommand]
        private void SelectImage()
        {
            string? path = PickImagePath?.Invoke();
            if (path == null) return;

            ClearImage();

            Mat image;
            try
            {
                // 按字节解码，路径里有中文或空格也能读
                image = Cv2.ImDecode(File.ReadAllBytes(path), ImreadModes.Color);
            }
            catch (Exception e)
            {
                _loadError = $"图像无法读取：{e.Message}";
                UpdateResult();
                return;
            }

            if (image.Empty())
            {
                image.Dispose();
                _loadError = "图像无法读取：不是受支持的图片格式，或文件内容已损坏";
                UpdateResult();
                return;
            }

            _source = image;
            _fileName = Path.GetFileName(path);
            SourceImage = image.ToBitmapSource();
            Detect();
        }

        [RelayCommand(CanExecute = nameof(CanSave))]
        private void Save()
        {
            if (!TryGetMmPerPx(out double mmPerPx)) return;

            _calibration.MmPerPx = mmPerPx;
            CalibrationStore.Save(_calibration);
            SavedText = DescribeSaved();
        }

        private void ClearImage()
        {
            _source?.Dispose();
            _source = null;
            _circle = null;
            _loadError = "";
            _detectError = "";
            _fileName = "";
            SourceImage = null;
        }

        private void Detect()
        {
            _circle = null;
            _detectError = "";

            if (_source != null)
            {
                var vision = VisionService.Run(_source, IsDarkObject);
                _circle = vision.Circle;
                _detectError = vision.Message;
                vision.Debug.Dispose();
                vision.Binary.Dispose();
            }

            UpdateResult();
        }

        private bool TryGetRealDiameter(out double realMm) =>
            double.TryParse(RealDiameter, out realMm) && realMm > 0;

        private bool TryGetMmPerPx(out double mmPerPx)
        {
            mmPerPx = 0;
            if (_circle == null || _circle.Diameter <= 0 || !TryGetRealDiameter(out double realMm)) return false;

            mmPerPx = realMm / _circle.Diameter;
            return true;
        }

        private void UpdateResult()
        {
            if (_source == null)
            {
                ResultText = _loadError != "" ? _loadError : "请先选择一张 Unity 保存的标定图片";
            }
            else if (_circle == null)
            {
                ResultText = $"{DescribeImage()}\n未检测到标定圆：{_detectError}";
            }
            else if (!TryGetRealDiameter(out double realMm) || _circle.Diameter <= 0)
            {
                ResultText =
                    $"{DescribeImage()}\n" +
                    $"圆心 ({_circle.CenterX:F1}, {_circle.CenterY:F1}) px\n" +
                    $"像素直径 {_circle.Diameter:F1} px\n\n" +
                    "请输入大于 0 的标定圆实际直径（mm）";
            }
            else
            {
                ResultText =
                    $"{DescribeImage()}\n" +
                    $"圆心 ({_circle.CenterX:F1}, {_circle.CenterY:F1}) px\n" +
                    $"像素直径 {_circle.Diameter:F1} px\n" +
                    $"实际直径 {realMm:F2} mm\n" +
                    $"像素当量 {realMm / _circle.Diameter:F5} mm/px";
            }

            SaveCommand.NotifyCanExecuteChanged();
        }

        private string DescribeImage() => $"{_fileName}（{_source!.Width}×{_source.Height}）";

        private string DescribeSaved() =>
            _calibration.MmPerPx is double saved ? $"已保存的像素当量：{saved:F5} mm/px" : "尚未保存像素当量";
    }
}
