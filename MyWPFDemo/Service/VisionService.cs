using OpenCvSharp;

namespace MyWPFDemo.Service
{
    public class CircleResult
    {
        public float CenterX { get; set; }
        public float CenterY { get; set; }
        public float Diameter { get; set; }
        public float Circularity { get; set; }
    }

    public class VisionResult
    {
        public Mat Debug { get; set; } = new();
        public Mat Binary { get; set; } = new();
        public CircleResult? Circle { get; set; }
        public string Message { get; set; } = "";
    }

    public static class VisionService
    {
        public static VisionResult Run(Mat source, bool darkObject = false)
        {
            var result = new VisionResult();

            // Unity 飞拍图已经是单通道灰度，不用再转；仿真相机给的是三通道
            using var converted = new Mat();
            Mat gray = source;
            if (source.Channels() != 1)
            {
                Cv2.CvtColor(source, converted, ColorConversionCodes.BGR2GRAY);//变灰度图
                gray = converted;
            }

            // darkObject = true 表示工件比背景暗（白底黑圆），二值化要把黑白反过来
            Cv2.Threshold(gray, result.Binary, 127, 255,
                darkObject ? ThresholdTypes.BinaryInv : ThresholdTypes.Binary);//二值化

            Cv2.FindContours(result.Binary, out Point[][] contours, out _,
                RetrievalModes.External, ContourApproximationModes.ApproxSimple);//查找轮廓

            // 标注要画彩色，单通道图先转成三通道，否则颜色标不出来
            if (source.Channels() == 1)
            {
                Cv2.CvtColor(source, result.Debug, ColorConversionCodes.GRAY2BGR);
            }
            else
            {
                source.CopyTo(result.Debug);
            }

            if (contours.Length == 0)
            {
                result.Message = "未找到工件";
                return result;
            }

            var contour = contours.OrderByDescending(c => Cv2.ContourArea(c)).First();//选择最大轮廓
            Cv2.MinEnclosingCircle(contour, out Point2f center, out float radius);//找到最大轮廓的最小外接圆

            double area = Cv2.ContourArea(contour);
            float circularity = (float)(area / (Math.PI * radius * radius));

            result.Circle = new CircleResult
            {
                CenterX = center.X,
                CenterY = center.Y,
                Diameter = radius * 2,
                Circularity = circularity
            };

            Cv2.DrawContours(result.Debug, new[] { contour }, -1, new Scalar(0, 255, 255), 1, LineTypes.AntiAlias);
            Cv2.Circle(result.Debug, (int)center.X, (int)center.Y, (int)radius, new Scalar(0, 255, 0), 2, LineTypes.AntiAlias);
            Cv2.Circle(result.Debug, (int)center.X, (int)center.Y, 4, new Scalar(0, 0, 255), -1, LineTypes.AntiAlias);
            Cv2.PutText(result.Debug, $"D={radius * 2:F1}px", new Point(center.X - 45, center.Y - radius - 10),
                HersheyFonts.HersheySimplex, 0.6, new Scalar(0, 255, 0), 2);

            result.Message = $"圆心 ({center.X:F1}, {center.Y:F1})\n直径 {radius * 2:F1} px\n圆度 {circularity:F3}";
            return result;
        }

        // Unity 飞拍图：Mono8 原始像素，自上而下逐行。像素长度和头里的宽高对不上就是坏帧，不进算法
        public static bool TryRunMono8(byte[] pixels, int width, int height, bool darkObject,
            out VisionResult? result, out string error)
        {
            if (width <= 0 || height <= 0 || pixels.Length != (long)width * height)
            {
                result = null;
                error = $"坏帧：头里 {width}×{height}，像素 {pixels.Length} 字节，对不上";
                return false;
            }

            using var image = Mat.FromPixelData(height, width, MatType.CV_8UC1, pixels);
            result = Run(image, darkObject);
            error = "";
            return true;
        }
    }
}
