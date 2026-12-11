using System.Windows;
using System.Windows.Input;
using Foom.Models;
using Foom.Services;
using Foom.ViewModels;

namespace Foom.Views;

public partial class FloatingControlBarWindow : Window
{
    public FloatingControlBarWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Critical: excludes this floating control bar from Windows Graphics Capture / Desktop Duplication
        NativeMethods.ExcludeWindowFromCapture(this);
    }

    public void PositionOnMonitor(MonitorItem monitor, VisualRefSource? refVisual = null)
    {
        Rect dipBounds = NativeMethods.PhysicalPixelsToDip(refVisual?.Visual, monitor.LeftPx, monitor.TopPx, monitor.PixelWidth, monitor.PixelHeight);
        UpdateLayout();
        double barWidth = ActualWidth > 10 ? ActualWidth : 420;
        double barHeight = ActualHeight > 10 ? ActualHeight : 64;

        // Place neatly near top-center of the selected monitor so bottom-left & bottom-right webcam corners stay clear
        Left = dipBounds.Left + (dipBounds.Width - barWidth) / 2.0;
        Top = dipBounds.Top + 20;
    }

    private void OnBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch
            {
                // Ignore if mouse was released mid-drag
            }
        }
    }
}
