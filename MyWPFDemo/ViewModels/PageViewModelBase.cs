using CommunityToolkit.Mvvm.ComponentModel;

namespace MyWPFDemo.ViewModels
{
    // 各页 ViewModel 的共同基类：页面还没做出来之前，界面上先显示页面名占位
    public abstract class PageViewModelBase : ObservableObject
    {
        public string Title { get; }

        protected PageViewModelBase(string title)
        {
            Title = title;
        }
    }
}
