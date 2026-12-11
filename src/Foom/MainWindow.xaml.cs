using System.ComponentModel;
using System.IO;
using System.Windows;
using Foom.Models;
using Foom.Services;
using Foom.ViewModels;
using Foom.Views;
using Microsoft.Win32;

namespace Foom;

public partial class MainWindow : Window, IRecordingUiCoordinator
{
    private readonly MainViewModel _viewModel;
    private CountdownWindow? _countdownWindow;
    private FloatingControlBarWindow? _floatingBarWindow;
    private WindowState _previousWindowState = WindowState.Normal;
    private bool _wasMinimizedForRecording;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _viewModel.AttachCoordinator(this, this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsSessionActive)
        {
            var answer = MessageBox.Show(
                this,
                "A recording is currently in progress. Stop and save the recording before exiting?",
                "Recording in Progress",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _viewModel.StopRecordingCommand.Execute(null);
        }

        CloseCountdown();
        CloseFloatingControlBar();
        base.OnClosing(e);
    }

    public void ShowCountdown(MonitorItem monitor)
    {
        CloseCountdown();
        _countdownWindow = new CountdownWindow(_viewModel);
        _countdownWindow.Show();
        _countdownWindow.PositionOnMonitor(monitor, new VisualRefSource(this));
        _countdownWindow.Activate();
    }

    public void CloseCountdown()
    {
        if (_countdownWindow != null)
        {
            try
            {
                _countdownWindow.Close();
            }
            catch
            {
                // Ignore close errors
            }
            _countdownWindow = null;
        }
    }

    public void ShowFloatingControlBar(MonitorItem monitor)
    {
        CloseFloatingControlBar();
        _floatingBarWindow = new FloatingControlBarWindow(_viewModel);
        _floatingBarWindow.Show();
        _floatingBarWindow.PositionOnMonitor(monitor, new VisualRefSource(this));
    }

    public void CloseFloatingControlBar()
    {
        if (_floatingBarWindow != null)
        {
            try
            {
                _floatingBarWindow.Close();
            }
            catch
            {
                // Ignore close errors
            }
            _floatingBarWindow = null;
        }
    }

    public void PrepareMainWindowForRecording(bool minimizeMainWindow)
    {
        if (minimizeMainWindow && WindowState != WindowState.Minimized)
        {
            _previousWindowState = WindowState;
            _wasMinimizedForRecording = true;
            WindowState = WindowState.Minimized;
        }
        else
        {
            _wasMinimizedForRecording = false;
        }
    }

    public void RestoreMainWindowAfterRecording()
    {
        if (_wasMinimizedForRecording)
        {
            WindowState = _previousWindowState == WindowState.Minimized ? WindowState.Normal : _previousWindowState;
            _wasMinimizedForRecording = false;
        }

        Activate();
    }

    public bool ConfirmDelete(string itemDescription)
    {
        var result = MessageBox.Show(
            this,
            $"Permanently delete {itemDescription}?",
            "Confirm Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        return result == MessageBoxResult.Yes;
    }

    public string? PickFolder(string currentDirectory)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose Local Recordings Folder",
            InitialDirectory = Directory.Exists(currentDirectory)
                ? currentDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };

        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    public string? PickJsonFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Google Desktop OAuth Credentials JSON",
            Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    public void CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true);
        }
        catch
        {
            // Ignore transient clipboard lock
        }
    }
}
