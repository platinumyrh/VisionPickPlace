using System.Windows;
using MyWPFDemo.ViewModels;
using MyWPFDemo.Service;

namespace MyWPFDemo
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            DataContext = new MainWindowViewModel();
        }

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!MotionService.IsConnected) return;

            MotionService.StopAxes(MotionService.Axes.Select(axis => axis.Axis).ToArray());
            MotionService.Disconnect();
        }
    }
}
