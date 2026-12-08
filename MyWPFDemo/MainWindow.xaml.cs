using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using MyWPFDemo.Pages;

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
        }

        private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // XAML 解析期间就会触发一次选中变化，那时 ContentHost 字段还没赋值
            if (ContentHost == null) return;

            var list = (ListBox)sender;
            var name = (list.SelectedItem as ListBoxItem)?.Content as string;

            ContentHost.Child = name switch
            {
                "视觉对位" => new VisionTestPage(),
                "临时测试" => new TestPage(),
                _ => new TextBlock
                {
                    Text = $"{name}（暂未实现）",
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x94, 0x9E)),
                    FontSize = 16
                }
            };
        }
    }
}