using System.Windows;
using System.Windows.Input;
using Foom.Models;
using Foom.Services;
using Foom.ViewModels;

namespace Foom.Views;

public partial class CountdownWindow : Window
{
    public CountdownWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeMethods.ExcludeWindowFromCapture(this);
    }

    public void PositionOnMonitor(MonitorItem monitor, VisualRefSource? refVisual = null)
    {
        Rect dipBounds = NativeMethods.PhysicalPixelsToDip(refVisual?.Visual, monitor.LeftPx, monitor.TopPx, monitor.PixelWidth, monitor.PixelHeight);
        Left = dipBounds.Left + (dipBounds.Width - Width) / 2.0;
        Top = dipBounds.Top + (dipBounds.Height - Height) / 2.0;
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel vm)
        {
            vm.CancelCountdown();
            e.Handled = true;
        }
    }
}

public sealed record VisualRefSource(System.Windows.Media.Visual? Visual);
