using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MyWPFDemo.Calibration;
using MyWPFDemo.Motion;
using MyWPFDemo.Vision;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace MyWPFDemo.Pages
{
    public partial class TestPage : UserControl
    {
        // 仿真设定：这台"虚拟相机"真实的像素当量，程序按它造图但标定时并不知道它
        private const double TrueScale = 0.1;
        private const double WorkpieceDiameterMm = 10.0;

        private static readonly (int Axis, string Name)[] Axes =
        {
            (0, "X"), (1, "Y"), (2, "Z"), (3, "传送带")
        };

        private const float DemoMoveSpeed = 100;

        // 九点标定跑完后留下的矩阵和网格范围，演示页要用它们把像素换算成机械坐标
        private AffineTransform? _transform;
        private double _gridCenterX;
        private double _gridCenterY;
        private double _gridStep;
        private bool _demoBusy;

        public TestPage()
        {
            InitializeComponent();
        }

        private void Run_Click(object sender, RoutedEventArgs e)
        {
            if (!double.TryParse(RealDiameterBox.Text, out double calibMm) || calibMm <= 0)
            {
                ResultText.Text = "请输入大于 0 的标定圆真实直径（mm）";
                return;
            }

            double calibDiameterPx = calibMm / TrueScale;
            if (calibDiameterPx > 240)
            {
                ResultText.Text = $"直径 {calibMm:F2} mm 在图上要占 {calibDiameterPx:F0} px，超出图像范围，请填小一点的值";
                return;
            }

            // 1) 拍标定板：真实直径已知，按真实当量算出图上该画多大
            using var calibSource = VisionService.CreateTestImage(
                400, 280, 200, 140, (float)(calibDiameterPx / 2), whiteBackground: true);
            var calib = VisionService.Run(calibSource, darkObject: true);

            if (calib.Circle == null)
            {
                ResultText.Text = "标定板里没找到圆";
                calib.Debug.Dispose();
                calib.Binary.Dispose();
                return;
            }

            // 2) 像素当量 = 真实尺寸 ÷ 图上尺寸
            double mmPerPx = calibMm / calib.Circle.Diameter;

            // 3) 拍一个工件，用刚标出的当量把像素换算回毫米，和它的真实值比
            using var workSource = VisionService.CreateTestImage(
                400, 280, 200, 140, (float)(WorkpieceDiameterMm / TrueScale / 2));
            var work = VisionService.Run(workSource);

            CalibImage.Source = calib.Debug.ToBitmapSource();
            calib.Debug.Dispose();
            calib.Binary.Dispose();

            if (work.Circle == null)
            {
                ResultText.Text = "工件里没找到圆";
                work.Debug.Dispose();
                work.Binary.Dispose();
                return;
            }

            WorkImage.Source = work.Debug.ToBitmapSource();
            work.Debug.Dispose();
            work.Binary.Dispose();

            double measuredMm = work.Circle.Diameter * mmPerPx;
            double errorMm = measuredMm - WorkpieceDiameterMm;
            double errorPercent = errorMm / WorkpieceDiameterMm * 100;

            ResultText.Text =
                $"标定圆：真实 {calibMm:F2} mm，图上 {calib.Circle.Diameter:F1} px\n" +
                $"像素当量：{mmPerPx:F5} mm/px\n" +
                $"（仿真设定值 {TrueScale:F5}，标定误差 {mmPerPx - TrueScale:+0.00000;-0.00000}）\n\n" +
                $"工件：真实 {WorkpieceDiameterMm:F2} mm\n" +
                $"图上 {work.Circle.Diameter:F1} px → 换算 {measuredMm:F3} mm\n" +
                $"误差 {errorMm:+0.000;-0.000} mm（{errorPercent:+0.00;-0.00}%）";
        }

        private void Connect_Click(object sender, RoutedEventArgs e)
        {
            int error = MotionService.Connect(IpBox.Text.Trim());
            ConnectText.Text = MotionService.IsConnected
                ? "已连接"
                : $"连接失败，错误码 {error}";
        }

        private void Disconnect_Click(object sender, RoutedEventArgs e)
        {
            int error = MotionService.Disconnect();
            ConnectText.Text = $"已断开（返回值 {error}）";
        }

        private void Read_Click(object sender, RoutedEventArgs e)
        {
            if (!MotionService.IsConnected)
            {
                PosText.Text = "请先连接控制器";
                return;
            }

            var lines = new List<string>();
            foreach (var (axis, name) in Axes)
            {
                int error = MotionService.GetAxisPos(axis, out float pos);
                lines.Add(error == 0
                    ? $"{name} 轴：{pos:F3}"
                    : $"{name} 轴：读取失败（错误码 {error}）");
            }

            PosText.Text = string.Join("\n", lines);
        }

        private void Move_Click(object sender, RoutedEventArgs e)
        {
            if (!MotionService.IsConnected)
            {
                MoveText.Text = "请先连接控制器";
                return;
            }

            if (!int.TryParse(AxisBox.Text, out int axis) ||
                !float.TryParse(TargetBox.Text, out float target) ||
                !float.TryParse(SpeedBox.Text, out float speed))
            {
                MoveText.Text = "轴号、目标位置、速度都要填数字";
                return;
            }

            int error = MotionService.SetSpeed(axis, speed);
            if (error != 0)
            {
                MoveText.Text = $"设置速度失败，错误码 {error}";
                return;
            }

            error = MotionService.MoveAbs(new[] { axis }, new[] { target });
            MoveText.Text = error == 0
                ? $"已下发移动指令：轴 {axis} → {target}，再点「读取四轴位置」看走到哪了"
                : $"移动失败，错误码 {error}";
        }

        private async void Calib_Click(object sender, RoutedEventArgs e)
        {
            if (!double.TryParse(CenterXBox.Text, out double centerX) ||
                !double.TryParse(CenterYBox.Text, out double centerY) ||
                !double.TryParse(StepBox.Text, out double step) || step <= 0)
            {
                CalibText.Text = "网格中心 X、Y 和步距都要填数字，步距要大于 0";
                return;
            }

            CalibButton.IsEnabled = false;
            CalibText.Text = "";

            try
            {
                var report = await CalibrationService.RunNinePointAsync(
                    centerX, centerY, step,
                    line => CalibText.Text += line + "\n",
                    mat => BoardImage.Source = mat.ToBitmapSource());

                CalibText.Text += "\n" + report.Message;

                if (report.Transform != null)
                {
                    _transform = report.Transform;
                    _gridCenterX = centerX;
                    _gridCenterY = centerY;
                    _gridStep = step;
                }
            }
            finally
            {
                CalibButton.IsEnabled = true;
            }
        }

        private async void DemoArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_demoBusy) return;

            if (_transform == null)
            {
                DemoText.Text = "还没有标定矩阵，请先到「九点标定」页跑一次标定";
                return;
            }

            if (!MotionService.IsConnected)
            {
                DemoText.Text = "请先到「运动控制」页连接控制器";
                return;
            }

            // 鼠标坐标 → 图像像素坐标：Stretch="Uniform" 时图像按比例缩放并居中显示
            System.Windows.Point p = e.GetPosition(DemoArea);
            double scale = Math.Min(DemoArea.Width / SimulatedCamera.Width, DemoArea.Height / SimulatedCamera.Height);
            double offsetX = (DemoArea.Width - SimulatedCamera.Width * scale) / 2;
            double offsetY = (DemoArea.Height - SimulatedCamera.Height * scale) / 2;
            double u = (p.X - offsetX) / scale;
            double v = (p.Y - offsetY) / scale;

            var (targetX, targetY) = _transform.ToMachine(u, v);

            // 超出 3×3 网格覆盖的范围，矩阵就是在外推，误差不可控，直接拦下
            if (Math.Abs(targetX - _gridCenterX) > _gridStep || Math.Abs(targetY - _gridCenterY) > _gridStep)
            {
                DemoText.Text =
                    $"目标点超出标定覆盖范围，已拦截\n\n" +
                    $"点的像素坐标 ({u:F1}, {v:F1})\n" +
                    $"换算机械坐标 X={targetX:F3}  Y={targetY:F3}\n" +
                    $"允许范围 X {_gridCenterX - _gridStep:F0} ~ {_gridCenterX + _gridStep:F0}，" +
                    $"Y {_gridCenterY - _gridStep:F0} ~ {_gridCenterY + _gridStep:F0}";
                return;
            }

            _demoBusy = true;
            try
            {
                MotionService.SetSpeed(0, DemoMoveSpeed);
                MotionService.SetSpeed(1, DemoMoveSpeed);

                int error = MotionService.MoveAbs(new[] { 0, 1 }, new[] { (float)targetX, (float)targetY });
                if (error != 0)
                {
                    DemoText.Text = $"移动指令失败，错误码 {error}";
                    return;
                }

                if (!await CalibrationService.WaitIdleAsync(0, 1))
                {
                    DemoText.Text = "等到位超时（超过 10 秒）";
                    return;
                }

                MotionService.GetAxisPos(0, out float actualX);
                MotionService.GetAxisPos(1, out float actualY);

                using var image = SimulatedCamera.Capture(actualX, actualY);
                var vision = VisionService.Run(image, darkObject: true);

                Cv2.Circle(image, (int)u, (int)v, 26, new Scalar(0, 255, 0), 2, LineTypes.AntiAlias);
                Cv2.Circle(image, (int)u, (int)v, 5, new Scalar(0, 255, 0), -1, LineTypes.AntiAlias);

                if (vision.Circle == null)
                {
                    DemoImage.Source = image.ToBitmapSource();
                    DemoText.Text = "移动完成，但没拍到标定圆";
                }
                else
                {
                    float centerU = vision.Circle.CenterX;
                    float centerV = vision.Circle.CenterY;
                    Cv2.Circle(image, (int)centerU, (int)centerV, 20, new Scalar(255, 0, 0), 2, LineTypes.AntiAlias);
                    Cv2.Circle(image, (int)centerU, (int)centerV, 3, new Scalar(255, 0, 0), -1, LineTypes.AntiAlias);

                    DemoImage.Source = image.ToBitmapSource();

                    var (calcX, calcY) = _transform.ToMachine(centerU, centerV);
                    double errorPx = Math.Sqrt((centerU - u) * (centerU - u) + (centerV - v) * (centerV - v));
                    double errorMm = Math.Sqrt((calcX - targetX) * (calcX - targetX) + (calcY - targetY) * (calcY - targetY));

                    DemoText.Text =
                        $"目标像素 ({u:F1}, {v:F1}) → 机械 X={targetX:F3}  Y={targetY:F3}\n" +
                        $"轴实际位置 X={actualX:F3}  Y={actualY:F3}\n" +
                        $"拍照找到圆心 ({centerU:F1}, {centerV:F1}) px\n\n" +
                        $"偏差 {errorPx:F2} px  /  {errorMm:F3} mm";
                }

                vision.Debug.Dispose();
                vision.Binary.Dispose();
            }
            finally
            {
                _demoBusy = false;
            }
        }
    }
}
