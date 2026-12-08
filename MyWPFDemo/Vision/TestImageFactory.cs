using OpenCvSharp;

namespace MyWPFDemo.Vision
{
    public static class TestImageFactory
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
    }
}
