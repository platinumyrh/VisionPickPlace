using OpenCvSharp;

namespace MyWPFDemo.Vision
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
        public static Mat CreateTestImage(int width, int height, float centerX, float centerY, float radius, bool whiteBackground = false)
        {
            // 标定板是白底黑圆，工件是黑底白圆，两种极性都要能造
            var background = whiteBackground ? new Scalar(230, 230, 230) : new Scalar(30, 30, 30);
            var circle = whiteBackground ? new Scalar(30, 30, 30) : new Scalar(230, 230, 230);

            var image = new Mat(height, width, MatType.CV_8UC3, background);
            Cv2.Circle(image, (int)centerX, (int)centerY, (int)radius, circle, -1, LineTypes.AntiAlias);
            return image;
        }

        public static VisionResult Run(Mat source, bool darkObject = false)
        {
            var result = new VisionResult();

            using var gray = new Mat();
            Cv2.CvtColor(source, gray, ColorConversionCodes.BGR2GRAY);//变灰度图

            // darkObject = true 表示工件比背景暗（白底黑圆），二值化要把黑白反过来
            Cv2.Threshold(gray, result.Binary, 127, 255,
                darkObject ? ThresholdTypes.BinaryInv : ThresholdTypes.Binary);//二值化

            Cv2.FindContours(result.Binary, out Point[][] contours, out _,
                RetrievalModes.External, ContourApproximationModes.ApproxSimple);//查找轮廓

            result.Debug = source.Clone();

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

            Cv2.Circle(result.Debug, (int)center.X, (int)center.Y, (int)radius, new Scalar(0, 255, 0), 2, LineTypes.AntiAlias);
            Cv2.Circle(result.Debug, (int)center.X, (int)center.Y, 4, new Scalar(0, 0, 255), -1, LineTypes.AntiAlias);
            Cv2.PutText(result.Debug, $"D={radius * 2:F1}px", new Point(center.X - 45, center.Y - radius - 10),
                HersheyFonts.HersheySimplex, 0.6, new Scalar(0, 255, 0), 2);

            result.Message = $"圆心 ({center.X:F1}, {center.Y:F1})\n直径 {radius * 2:F1} px\n圆度 {circularity:F3}";
            return result;
        }
    }
}
