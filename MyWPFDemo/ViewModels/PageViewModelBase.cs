using CommunityToolkit.Mvvm.ComponentModel;

namespace MyWPFDemo.ViewModels
{
    // 各页 ViewModel 的共同基类，只负责提供页面名 Title
    public abstract class PageViewModelBase : ObservableObject
    {
        public string Title { get; }

        protected PageViewModelBase(string title)
        {
            Title = title;
        }
    }
}
