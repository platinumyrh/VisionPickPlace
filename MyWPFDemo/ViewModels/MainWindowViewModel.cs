using CommunityToolkit.Mvvm.ComponentModel;
using MyWPFDemo.Models;
using MyWPFDemo.Service;

namespace MyWPFDemo.ViewModels
{
    public partial class MainWindowViewModel : ObservableObject
    {
        public IReadOnlyList<NavItem> NavItems { get; }

        [ObservableProperty]
        private NavItem _selectedNavItem = null!;

        // 当前页面的 ViewModel；界面上由 DataTemplate 决定它长什么样
        [ObservableProperty]
        private object? _currentViewModel;

        public MainWindowViewModel()
        {
            // 标定结果只有一份：启动时从 calibration.json 读回来，标定页写它、视觉对位页读它
            var calibration = CalibrationStore.Load();

            // Unity 仿真服务端只有一份：监控页开关它，标定页通过它发拍照请求
            var unityHost = new UnitySimulationHost();

            // 生产流程状态只有一份：生产记录页与实时监控页都读取它，避免各自复制料盘状态
            var production = new ProductionViewModel(calibration, unityHost);

            // 控制器连接状态只有一份：实时监控页负责连接/断开/急停，手动调试页读取共享状态
            var connection = new ControllerConnectionViewModel();

            // 每个页面的 ViewModel 只建一次，来回切页不会丢状态
            NavItems = new[]
            {
                new NavItem { Title = "实时监控", ViewModel = new MonitorViewModel(unityHost, production, connection) },
                new NavItem { Title = "视觉对位", ViewModel = new VisionAlignViewModel(calibration) },
                new NavItem { Title = "标定", ViewModel = new CalibrationViewModel(calibration, unityHost) },
                new NavItem { Title = "配方管理", ViewModel = new RecipeViewModel() },
                new NavItem { Title = "手动调试", ViewModel = new ManualDebugViewModel(connection) },
                new NavItem { Title = "报警记录", ViewModel = new AlarmViewModel() },
                new NavItem { Title = "生产记录", ViewModel = production },
                new NavItem { Title = "系统日志", ViewModel = new LogViewModel() },
                new NavItem { Title = "用户权限", ViewModel = new UserAuthViewModel() }
            };

            SelectedNavItem = NavItems[1];
        }

        partial void OnSelectedNavItemChanged(NavItem value) => CurrentViewModel = value.ViewModel;
    }
}
