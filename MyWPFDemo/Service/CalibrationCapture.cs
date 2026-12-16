using System.Windows.Media.Imaging;
using OpenCvSharp.WpfExtensions;
using UnityBridge;

namespace MyWPFDemo.Service
{
    public sealed class CalibrationCaptureResult
    {
        public BitmapSource DebugImage { get; init; } = null!;
        public CircleResult? Circle { get; init; }
        public string VisionMessage { get; init; } = "";
    }

    // 拍照响应帧的格式校验与圆形识别，单点验证和自动九点共用
    public static class CalibrationCapture
    {
        private const ushort CaptureResponseType = 2;
        private const ushort Mono8Format = 1;

        public static bool TryAnalyze(GrayImageFrame? frame, out CalibrationCaptureResult? result, out string error)
        {
            result = null;
            if (frame == null)
            {
                error = "没有收到图像帧";
                return false;
            }
            if (frame.MessageType != CaptureResponseType)
            {
                error = $"收到非拍照响应帧（type={frame.MessageType}），已拒绝";
                return false;
            }
            if (frame.Format != Mono8Format)
            {
                error = $"不支持的图像格式 format={frame.Format}（只支持 Mono8）";
                return false;
            }
            if (frame.Width <= 0 || frame.Height <= 0)
            {
                error = $"图像尺寸无效：{frame.Width}×{frame.Height}";
                return false;
            }

            if (!VisionService.TryRunMono8(frame.Pixels, frame.Width, frame.Height, darkObject: false,
                    out VisionResult? vision, out string frameError) || vision == null)
            {
                error = string.IsNullOrEmpty(frameError) ? "图像内容无法解析" : frameError;
                return false;
            }

            try
            {
                result = new CalibrationCaptureResult
                {
                    DebugImage = vision.Debug.ToBitmapSource(),
                    Circle = vision.Circle,
                    VisionMessage = vision.Message
                };
                error = "";
                return true;
            }
            finally
            {
                vision.Debug.Dispose();
                vision.Binary.Dispose();
            }
        }
    }
}
