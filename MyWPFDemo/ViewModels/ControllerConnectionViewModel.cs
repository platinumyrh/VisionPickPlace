using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels
{
    // 控制器（RTSys 模拟器）连接状态只有一份：实时监控页负责连接/断开/急停，
    // 手动调试页和其他需要判断连接的页面读取同一个实例
    public partial class ControllerConnectionViewModel : ObservableObject
    {
        [ObservableProperty]
        private string _ip = "127.0.0.1";

        [ObservableProperty]
        private string _connectText = "控制器未连接";

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private string _actionText = "";

        public bool CanEditIp => !IsConnected;

        public event Action? EmergencyStopped;

        partial void OnIsConnectedChanged(bool value)
        {
            OnPropertyChanged(nameof(CanEditIp));
            ConnectCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
            EmergencyStopCommand.NotifyCanExecuteChanged();
        }

        public void SyncFromService()
        {
            bool connected = MotionService.IsConnected;
            if (IsConnected != connected) IsConnected = connected;
            if (connected) ConnectText = "控制器已连接";
        }

        [RelayCommand(CanExecute = nameof(CanConnect))]
        private void Connect()
        {
            int error = MotionService.Connect(Ip.Trim());
            if (MotionService.IsConnected)
            {
                IsConnected = true;
                ConnectText = "控制器已连接";
                return;
            }

            IsConnected = false;
            ConnectText = $"连接失败，错误码 {error}";
        }

        [RelayCommand(CanExecute = nameof(CanDisconnect))]
        private void Disconnect()
        {
            // 断开前停止所有轴，避免连续运动在控制器端继续运行。
            if (MotionService.IsConnected)
                MotionService.StopAxes(MotionService.Axes.Select(axis => axis.Axis).ToArray());

            int error = MotionService.Disconnect();
            IsConnected = MotionService.IsConnected;
            ConnectText = $"控制器已断开（返回值 {error}）";
        }

        [RelayCommand(CanExecute = nameof(CanOperate))]
        private void EmergencyStop()
        {
            int error = MotionService.RapidStop();
            ActionText = error == 0
                ? "已下发急停：取消当前运动和缓冲运动。等轴状态显示「停止」再下发移动；若此前点过暂停，需再点一次急停才能解除暂停状态"
                : $"急停失败，错误码 {error}";
            EmergencyStopped?.Invoke();
        }

        // 轮询读取失败时由监控页调用：关闭连接并同步共享状态，通知手动调试清理界面
        public void DisconnectAfterReadError(string message)
        {
            if (MotionService.IsConnected)
                MotionService.Disconnect();

            IsConnected = MotionService.IsConnected;
            ConnectText = message;
        }

        private bool CanConnect() => !IsConnected;
        private bool CanDisconnect() => IsConnected;
        private bool CanOperate() => IsConnected;
    }
}
