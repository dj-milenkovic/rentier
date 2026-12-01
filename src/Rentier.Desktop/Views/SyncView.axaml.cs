using Avalonia.Controls;
using ReactiveUI.Avalonia;
using Rentier.Desktop.Extensions;
using Rentier.Desktop.ViewModels;

namespace Rentier.Desktop.Views;

public partial class SyncView : ReactiveUserControl<SyncViewModel>
{
    public SyncView()
    {
        InitializeComponent();
        this.ActivateViewModelOnLoad();

        var scrollViewer = this.FindControl<ScrollViewer>("LogScrollViewer");
        if (scrollViewer is not null)
        {
            scrollViewer.ScrollChanged += (_, _) =>
            {
                const double threshold = 50.0;
                if (scrollViewer.Offset.Y >= scrollViewer.Extent.Height - scrollViewer.Viewport.Height - threshold)
                    scrollViewer.ScrollToEnd();
            };
        }
    }
}

