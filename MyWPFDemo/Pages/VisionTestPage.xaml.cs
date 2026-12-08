using System.Windows.Controls;

namespace MyWPFDemo.Pages
{
    public partial class VisionTestPage : UserControl
    {
        // DataContext 由主窗口的 DataTemplate 给出，这里不再自己 new
        public VisionTestPage()
        {
            InitializeComponent();
        }
    }
}
