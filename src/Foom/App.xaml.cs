using System.Windows;
using System.Windows.Threading;
using Foom.Services;
using Foom.ViewModels;

namespace Foom;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var deviceService = new DeviceDiscoveryService();
        var recordingService = new ScreenRecordingService();
        var localRecordingsService = new LocalRecordingsService();
        var hotkeyService = new GlobalHotkeyService();
        var oauthConfigService = new OAuthConfigService();
        var dpapiTokenStore = new DpapiTokenDataStore();
        var googleDriveService = new GoogleDriveService(oauthConfigService, dpapiTokenStore);

        _mainViewModel = new MainViewModel(
            deviceService,
            recordingService,
            localRecordingsService,
            hotkeyService,
            oauthConfigService,
            googleDriveService);

        var mainWindow = new MainWindow(_mainViewModel);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"An unexpected error occurred:\n\n{e.Exception.Message}",
            "Foom Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        base.OnExit(e);
    }
}
