using System.Windows.Controls;
using MyWPFDemo.ViewModels;

namespace MyWPFDemo.Pages
{
    public partial class ProductionPage : UserControl
    {
        private ProductionViewModel? _viewModel;

        public ProductionPage()
        {
            InitializeComponent();

            Loaded += (_, _) =>
            {
                _viewModel = (ProductionViewModel)DataContext;
                _viewModel.Start();
            };
            Unloaded += (_, _) => _viewModel?.Stop();
        }
    }
}
