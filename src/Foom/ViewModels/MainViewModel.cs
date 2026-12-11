using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Foom.Models;
using Foom.Mvvm;
using Foom.Services;
using ScreenRecorderLib;

namespace Foom.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int SmallPresetPx = 180;
    private const int MediumPresetPx = 260;
    private const int LargePresetPx = 360;

    private readonly DeviceDiscoveryService _deviceService;
    private readonly ScreenRecordingService _recordingService;
    private readonly LocalRecordingsService _localRecordingsService;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly OAuthConfigService _oauthConfigService;
    private readonly GoogleDriveService _driveService;
    private readonly DispatcherTimer _uiTimer;

    private IRecordingUiCoordinator? _uiCoordinator;
    private CancellationTokenSource? _countdownCts;
    private CancellationTokenSource? _signInCts;
    private CancellationTokenSource? _uploadCts;
    private CameraItem? _lastSelectedRealCamera;
    private bool _suppressCameraSync;

    private MonitorItem? _selectedMonitor;
    private MicrophoneItem? _selectedMicrophone;
    private LoopbackItem? _selectedSystemAudioOutput;
    private CameraItem? _selectedCamera;

    private bool _captureSystemAudio = true;
    private bool _isWebcamEnabled = true;
    private WebcamPosition _webcamPosition = WebcamPosition.BottomLeft;
    private WebcamSizePreset _webcamSizePreset = WebcamPosition.BottomLeft == 0 ? WebcamSizePreset.Medium : WebcamSizePreset.Medium;
    private int _webcamHeightPixels = MediumPresetPx;
    private int _selectedCountdownSeconds = 3;
    private bool _minimizeOnRecord = true;
    private bool _useHardwareEncoding;

    private string _outputDirectory;
    private string _statusMessage = "Ready to record • Saving locally first as crash-safe Fragmented MP4 (H.264)";
    private string _hotkeyStatusText = "Initializing global hotkeys...";
    private bool _isErrorStatus;

    private RecordingWorkflowState _workflowState = RecordingWorkflowState.Idle;
    private int _countdownRemaining;
    private string _elapsedText = "00:00";
    private string? _currentRecordingPath;

    // Google Drive state
    private bool _hasOAuthCredentials;
    private string _oauthCredentialsHint = string.Empty;
    private bool _isOAuthSetupOpen;
    private string _oauthClientIdInput = string.Empty;
    private string _oauthClientSecretInput = string.Empty;
    private bool _isSigningInDrive;
    private bool _isDriveSignedIn;
    private string _driveAccountText = "Not signed in";
    private bool _isLoadingDriveList;
    private bool _autoUploadToDrive = true;
    private bool _removeLocalAfterUpload;
    private bool _isDriveTabSelected;

    // Active / Completed / Failed Upload Banner state
    private LocalRecordingItem? _activeOrFailedUploadItem;
    private bool _isUploadInProgress;
    private string _activeUploadTitle = string.Empty;
    private double _activeUploadPercent;
    private string _activeUploadBytesText = string.Empty;
    private bool _hasFailedUploadBanner;
    private string _failedUploadMessage = string.Empty;
    private string? _latestShareLink;
    private string _latestSharedFileName = string.Empty;
    private string _copyBannerButtonText = "📋 Copy link";

    public MainViewModel(
        DeviceDiscoveryService deviceService,
        ScreenRecordingService recordingService,
        LocalRecordingsService localRecordingsService,
        GlobalHotkeyService hotkeyService,
        OAuthConfigService oauthConfigService,
        GoogleDriveService driveService)
    {
        _deviceService = deviceService;
        _recordingService = recordingService;
        _localRecordingsService = localRecordingsService;
        _hotkeyService = hotkeyService;
        _oauthConfigService = oauthConfigService;
        _driveService = driveService;

        _outputDirectory = _localRecordingsService.DefaultOutputDirectory;

        Monitors = [];
        Microphones = [];
        SystemAudioOutputs = [];
        Cameras = [];
        LocalRecordings = [];
        DriveRecordings = [];
        CountdownChoices = [3, 5, 0];

        RefreshDevicesCommand = new RelayCommand(RefreshDevices, () => IsIdle);
        StartRecordingCommand = new AsyncRelayCommand(StartRecordingFlowAsync, () => IsIdle && SelectedMonitor != null);
        CancelCountdownCommand = new RelayCommand(CancelCountdown, () => IsCountingDown);
        PauseOrResumeCommand = new RelayCommand(TogglePauseOrResume, () => IsRecording || IsPaused);
        StopRecordingCommand = new RelayCommand(StopRecording, () => IsRecording || IsPaused);

        SetWebcamBottomLeftCommand = new RelayCommand(() => WebcamPosition = WebcamPosition.BottomLeft);
        SetWebcamBottomRightCommand = new RelayCommand(() => WebcamPosition = WebcamPosition.BottomRight);
        ToggleWebcamPositionCommand = new RelayCommand(ToggleWebcamPosition);
        ToggleWebcamEnabledCommand = new RelayCommand(() => IsWebcamEnabled = !IsWebcamEnabled);
        SetWebcamSizePresetCommand = new RelayCommand(ApplySizePresetFromParameter);
        CycleWebcamSizeCommand = new RelayCommand(CycleWebcamSize);
        TurnOffWebcamCommand = new RelayCommand(() => IsWebcamEnabled = false);

        ChangeOutputFolderCommand = new RelayCommand(ChangeOutputFolder, () => IsIdle);
        OpenOutputFolderCommand = new RelayCommand(() => _localRecordingsService.RevealInExplorer(OutputDirectory));
        RefreshRecordingsCommand = new RelayCommand(RefreshLocalRecordings);

        // Library tabs
        SelectLocalTabCommand = new RelayCommand(() => IsDriveTabSelected = false);
        SelectDriveTabCommand = new RelayCommand(() => IsDriveTabSelected = true);

        // Local file actions
        PlayRecordingCommand = new RelayCommand(p =>
        {
            if (p is LocalRecordingItem item)
                _localRecordingsService.OpenFile(item.FilePath);
        });
        RevealRecordingCommand = new RelayCommand(p =>
        {
            if (p is LocalRecordingItem item)
                _localRecordingsService.RevealInExplorer(item.FilePath);
        });
        BeginRenameCommand = new RelayCommand(p =>
        {
            if (p is LocalRecordingItem item)
            {
                foreach (var other in LocalRecordings)
                    other.IsRenaming = false;
                item.EditableName = item.DisplayTitle;
                item.IsRenaming = true;
            }
        });
        CommitRenameCommand = new RelayCommand(CommitLocalRename);
        CancelRenameCommand = new RelayCommand(p =>
        {
            if (p is LocalRecordingItem item)
                item.IsRenaming = false;
        });
        DeleteRecordingCommand = new RelayCommand(DeleteLocalRecording);

        // Google Drive OAuth & Upload actions
        ToggleOAuthSetupCommand = new RelayCommand(() => IsOAuthSetupOpen = !IsOAuthSetupOpen);
        CloseOAuthSetupCommand = new RelayCommand(() => IsOAuthSetupOpen = false);
        SaveOAuthCredentialsCommand = new RelayCommand(SaveOAuthFromInputs, () => !IsSigningInDrive);
        SaveAndSignInOAuthCommand = new AsyncRelayCommand(SaveAndSignInOAuthAsync, () => !IsSigningInDrive && !IsDriveSignedIn);
        OpenGoogleCloudDriveApiCommand = new RelayCommand(() => OpenShareLink("https://console.cloud.google.com/apis/library/drive.googleapis.com"));
        OpenGoogleCloudCredentialsCommand = new RelayCommand(() => OpenShareLink("https://console.cloud.google.com/apis/credentials"));

        ImportOAuthCredentialsCommand = new RelayCommand(ImportOAuthCredentials, () => !IsSigningInDrive);
        SignInGoogleCommand = new AsyncRelayCommand(SignInGoogleAsync, () => !IsSigningInDrive && !IsDriveSignedIn);
        CancelSignInCommand = new RelayCommand(() => _signInCts?.Cancel(), () => IsSigningInDrive);
        SignOutGoogleCommand = new AsyncRelayCommand(SignOutGoogleAsync, () => IsDriveSignedIn && !IsUploadInProgress);
        RefreshDriveRecordingsCommand = new AsyncRelayCommand(RefreshDriveRecordingsAsync, () => IsDriveSignedIn && !IsLoadingDriveList);

        UploadLocalRecordingCommand = new AsyncRelayCommand(
            p => p is LocalRecordingItem item ? UploadLocalRecordingAsync(item) : Task.CompletedTask,
            p => IsDriveSignedIn && !IsUploadInProgress && p is LocalRecordingItem { IsUploading: false });

        RetryFailedBannerUploadCommand = new AsyncRelayCommand(
            () => _activeOrFailedUploadItem != null ? UploadLocalRecordingAsync(_activeOrFailedUploadItem) : Task.CompletedTask,
            () => IsDriveSignedIn && !IsUploadInProgress && _activeOrFailedUploadItem != null);

        CancelActiveUploadCommand = new RelayCommand(() => _uploadCts?.Cancel(), () => IsUploadInProgress);
        DismissBannerCommand = new RelayCommand(() =>
        {
            HasFailedUploadBanner = false;
            LatestShareLink = null;
        });

        CopyShareLinkCommand = new RelayCommand(CopyShareLink);
        OpenShareLinkCommand = new RelayCommand(OpenShareLink);

        // Past Google Drive recordings management
        BeginDriveRenameCommand = new RelayCommand(p =>
        {
            if (p is DriveRecordingItem item)
            {
                foreach (var other in DriveRecordings)
                    other.IsRenaming = false;
                item.EditableName = item.DisplayTitle;
                item.IsRenaming = true;
            }
        });
        CommitDriveRenameCommand = new AsyncRelayCommand(CommitDriveRenameAsync);
        CancelDriveRenameCommand = new RelayCommand(p =>
        {
            if (p is DriveRecordingItem item)
                item.IsRenaming = false;
        });
        TurnOffDriveSharingCommand = new AsyncRelayCommand(TurnOffDriveSharingAsync);
        EnableDriveSharingCommand = new AsyncRelayCommand(EnableDriveSharingAsync);
        DeleteDriveRecordingCommand = new AsyncRelayCommand(DeleteDriveRecordingAsync);

        _recordingService.StatusChanged += OnRecorderStatusChanged;
        _recordingService.RecordingCompleted += OnRecorderCompleted;
        _recordingService.RecordingFailed += OnRecorderFailed;

        _hotkeyService.StartOrStopPressed += OnGlobalStartOrStop;
        _hotkeyService.PauseOrResumePressed += (_, _) => RunOnUi(TogglePauseOrResume);
        _hotkeyService.MoveWebcamPressed += (_, _) => RunOnUi(ToggleWebcamPosition);
        _hotkeyService.ToggleWebcamPressed += (_, _) => RunOnUi(() => IsWebcamEnabled = !IsWebcamEnabled);

        _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, OnUiTimerTick, Application.Current.Dispatcher);

        RefreshDevices();
        RefreshLocalRecordings();
        RefreshOAuthCredentialsStatus();
    }

    public ObservableCollection<MonitorItem> Monitors { get; }
    public ObservableCollection<MicrophoneItem> Microphones { get; }
    public ObservableCollection<LoopbackItem> SystemAudioOutputs { get; }
    public ObservableCollection<CameraItem> Cameras { get; }
    public ObservableCollection<LocalRecordingItem> LocalRecordings { get; }
    public ObservableCollection<DriveRecordingItem> DriveRecordings { get; }
    public IReadOnlyList<int> CountdownChoices { get; }

    public RelayCommand RefreshDevicesCommand { get; }
    public AsyncRelayCommand StartRecordingCommand { get; }
    public RelayCommand CancelCountdownCommand { get; }
    public RelayCommand PauseOrResumeCommand { get; }
    public RelayCommand StopRecordingCommand { get; }

    public RelayCommand SetWebcamBottomLeftCommand { get; }
    public RelayCommand SetWebcamBottomRightCommand { get; }
    public RelayCommand ToggleWebcamPositionCommand { get; }
    public RelayCommand ToggleWebcamEnabledCommand { get; }
    public RelayCommand SetWebcamSizePresetCommand { get; }
    public RelayCommand CycleWebcamSizeCommand { get; }
    public RelayCommand TurnOffWebcamCommand { get; }

    public RelayCommand ChangeOutputFolderCommand { get; }
    public RelayCommand OpenOutputFolderCommand { get; }
    public RelayCommand RefreshRecordingsCommand { get; }

    public RelayCommand SelectLocalTabCommand { get; }
    public RelayCommand SelectDriveTabCommand { get; }

    public RelayCommand PlayRecordingCommand { get; }
    public RelayCommand RevealRecordingCommand { get; }
    public RelayCommand BeginRenameCommand { get; }
    public RelayCommand CommitRenameCommand { get; }
    public RelayCommand CancelRenameCommand { get; }
    public RelayCommand DeleteRecordingCommand { get; }

    public RelayCommand ToggleOAuthSetupCommand { get; }
    public RelayCommand CloseOAuthSetupCommand { get; }
    public RelayCommand SaveOAuthCredentialsCommand { get; }
    public AsyncRelayCommand SaveAndSignInOAuthCommand { get; }
    public RelayCommand OpenGoogleCloudDriveApiCommand { get; }
    public RelayCommand OpenGoogleCloudCredentialsCommand { get; }
    public RelayCommand ImportOAuthCredentialsCommand { get; }
    public AsyncRelayCommand SignInGoogleCommand { get; }
    public RelayCommand CancelSignInCommand { get; }
    public AsyncRelayCommand SignOutGoogleCommand { get; }
    public AsyncRelayCommand RefreshDriveRecordingsCommand { get; }
    public AsyncRelayCommand UploadLocalRecordingCommand { get; }
    public AsyncRelayCommand RetryFailedBannerUploadCommand { get; }
    public RelayCommand CancelActiveUploadCommand { get; }
    public RelayCommand DismissBannerCommand { get; }
    public RelayCommand CopyShareLinkCommand { get; }
    public RelayCommand OpenShareLinkCommand { get; }

    public RelayCommand BeginDriveRenameCommand { get; }
    public AsyncRelayCommand CommitDriveRenameCommand { get; }
    public RelayCommand CancelDriveRenameCommand { get; }
    public AsyncRelayCommand TurnOffDriveSharingCommand { get; }
    public AsyncRelayCommand EnableDriveSharingCommand { get; }
    public AsyncRelayCommand DeleteDriveRecordingCommand { get; }

    public void AttachCoordinator(IRecordingUiCoordinator coordinator, Window mainWindow)
    {
        _uiCoordinator = coordinator;
        _hotkeyService.Attach(mainWindow);
        HotkeyStatusText = _hotkeyService.RegistrationSummary;
        _ = TryRestoreDriveSessionOnStartupAsync();
    }

    private async Task TryRestoreDriveSessionOnStartupAsync()
    {
        RefreshOAuthCredentialsStatus();
        if (!HasOAuthCredentials)
            return;

        bool restored = await _driveService.TrySilentRestoreSessionAsync();
        if (restored)
        {
            IsDriveSignedIn = true;
            DriveAccountText = _driveService.SignedInAccountSummary;
            SetStatus($"Restored DPAPI-encrypted Google Drive session ({DriveAccountText})", isError: false);
            await RefreshDriveRecordingsAsync();
        }
    }

    public MonitorItem? SelectedMonitor
    {
        get => _selectedMonitor;
        set
        {
            if (SetProperty(ref _selectedMonitor, value))
            {
                OnPropertyChanged(nameof(PreviewWebcamHeightDip));
                OnPropertyChanged(nameof(PreviewWebcamWidthDip));
                OnPropertyChanged(nameof(SelectedMonitorResolutionText));
                StartRecordingCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string SelectedMonitorResolutionText
        => _selectedMonitor is null
            ? "No display selected"
            : $"{_selectedMonitor.PixelWidth} × {_selectedMonitor.PixelHeight} px";

    public MicrophoneItem? SelectedMicrophone
    {
        get => _selectedMicrophone;
        set => SetProperty(ref _selectedMicrophone, value);
    }

    public LoopbackItem? SelectedSystemAudioOutput
    {
        get => _selectedSystemAudioOutput;
        set => SetProperty(ref _selectedSystemAudioOutput, value);
    }

    public bool CaptureSystemAudio
    {
        get => _captureSystemAudio;
        set => SetProperty(ref _captureSystemAudio, value);
    }

    public CameraItem? SelectedCamera
    {
        get => _selectedCamera;
        set
        {
            if (SetProperty(ref _selectedCamera, value))
            {
                if (value is { IsOff: false })
                {
                    _lastSelectedRealCamera = value;
                }

                if (!_suppressCameraSync)
                {
                    _suppressCameraSync = true;
                    IsWebcamEnabled = value is { IsOff: false };
                    _suppressCameraSync = false;
                }

                OnPropertyChanged(nameof(HasRealCameraSelected));
                OnPropertyChanged(nameof(PreviewWebcamVisible));
            }
        }
    }

    public bool IsWebcamEnabled
    {
        get => _isWebcamEnabled;
        set
        {
            if (value && Cameras.All(c => c.IsOff))
            {
                SetStatus("No camera detected on this machine.", isError: false);
                value = false;
            }

            if (SetProperty(ref _isWebcamEnabled, value))
            {
                if (!_suppressCameraSync)
                {
                    _suppressCameraSync = true;
                    if (value && (SelectedCamera == null || SelectedCamera.IsOff))
                    {
                        var fallbackCam = _lastSelectedRealCamera ?? Cameras.FirstOrDefault(c => !c.IsOff);
                        if (fallbackCam != null)
                            SelectedCamera = fallbackCam;
                    }
                    else if (!value && IsIdle)
                    {
                        SelectedCamera = CameraItem.Off;
                    }
                    _suppressCameraSync = false;
                }

                OnPropertyChanged(nameof(PreviewWebcamVisible));
                OnPropertyChanged(nameof(WebcamToggleButtonLabel));
                PushLiveWebcamUpdateIfActive();
            }
        }
    }

    public bool HasRealCameraSelected => SelectedCamera is { IsOff: false } || _lastSelectedRealCamera != null;
    public bool PreviewWebcamVisible => IsWebcamEnabled && (SelectedCamera is { IsOff: false } || (!IsIdle && _recordingService.HasActiveWebcamSession));

    public WebcamPosition WebcamPosition
    {
        get => _webcamPosition;
        set
        {
            if (SetProperty(ref _webcamPosition, value))
            {
                OnPropertyChanged(nameof(IsBottomLeft));
                OnPropertyChanged(nameof(IsBottomRight));
                OnPropertyChanged(nameof(WebcamCornerShortLabel));
                PushLiveWebcamUpdateIfActive();
            }
        }
    }

    public bool IsBottomLeft => WebcamPosition == WebcamPosition.BottomLeft;
    public bool IsBottomRight => WebcamPosition == WebcamPosition.BottomRight;
    public string WebcamCornerShortLabel => WebcamPosition == WebcamPosition.BottomLeft ? "BL" : "BR";

    public WebcamSizePreset WebcamSizePreset
    {
        get => _webcamSizePreset;
        private set
        {
            if (SetProperty(ref _webcamSizePreset, value))
            {
                OnPropertyChanged(nameof(IsSmallWebcam));
                OnPropertyChanged(nameof(IsMediumWebcam));
                OnPropertyChanged(nameof(IsLargeWebcam));
                OnPropertyChanged(nameof(WebcamSizeShortLabel));
            }
        }
    }

    public bool IsSmallWebcam => WebcamSizePreset == WebcamSizePreset.Small;
    public bool IsMediumWebcam => WebcamSizePreset == WebcamSizePreset.Medium;
    public bool IsLargeWebcam => WebcamSizePreset == WebcamSizePreset.Large;

    public string WebcamSizeShortLabel => WebcamSizePreset switch
    {
        WebcamSizePreset.Small => "S",
        WebcamSizePreset.Medium => "M",
        WebcamSizePreset.Large => "L",
        _ => $"{WebcamHeightPixels}p"
    };

    public string WebcamToggleButtonLabel => IsWebcamEnabled ? "Cam On" : "Cam Off";

    public int WebcamHeightPixels
    {
        get => _webcamHeightPixels;
        set
        {
            int clamped = Math.Clamp(value, 140, 480);
            if (SetProperty(ref _webcamHeightPixels, clamped))
            {
                WebcamSizePreset = clamped switch
                {
                    SmallPresetPx => WebcamSizePreset.Small,
                    MediumPresetPx => WebcamSizePreset.Medium,
                    LargePresetPx => WebcamSizePreset.Large,
                    _ => WebcamSizePreset.Custom
                };

                OnPropertyChanged(nameof(WebcamSizeShortLabel));
                OnPropertyChanged(nameof(PreviewWebcamHeightDip));
                OnPropertyChanged(nameof(PreviewWebcamWidthDip));
                PushLiveWebcamUpdateIfActive();
            }
        }
    }

    public double PreviewWebcamHeightDip
    {
        get
        {
            int monHeight = SelectedMonitor?.PixelHeight > 0 ? SelectedMonitor.PixelHeight : 1080;
            double ratio = (double)WebcamHeightPixels / monHeight;
            return Math.Clamp(ratio * 216.0, 26.0, 115.0);
        }
    }

    public double PreviewWebcamWidthDip => Math.Round(PreviewWebcamHeightDip * (16.0 / 9.0), 1);

    public int SelectedCountdownSeconds
    {
        get => _selectedCountdownSeconds;
        set => SetProperty(ref _selectedCountdownSeconds, value);
    }

    public bool MinimizeOnRecord
    {
        get => _minimizeOnRecord;
        set => SetProperty(ref _minimizeOnRecord, value);
    }

    public bool UseHardwareEncoding
    {
        get => _useHardwareEncoding;
        set => SetProperty(ref _useHardwareEncoding, value);
    }

    public string OutputDirectory
    {
        get => _outputDirectory;
        set
        {
            if (SetProperty(ref _outputDirectory, value))
            {
                RefreshLocalRecordings();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsErrorStatus
    {
        get => _isErrorStatus;
        private set => SetProperty(ref _isErrorStatus, value);
    }

    public string HotkeyStatusText
    {
        get => _hotkeyStatusText;
        private set => SetProperty(ref _hotkeyStatusText, value);
    }

    // Google Drive Bindable Properties
    public bool HasOAuthCredentials
    {
        get => _hasOAuthCredentials;
        private set => SetProperty(ref _hasOAuthCredentials, value);
    }

    public string OAuthCredentialsHint
    {
        get => _oauthCredentialsHint;
        private set => SetProperty(ref _oauthCredentialsHint, value);
    }

    public bool IsOAuthSetupOpen
    {
        get => _isOAuthSetupOpen;
        set => SetProperty(ref _isOAuthSetupOpen, value);
    }

    public string OAuthClientIdInput
    {
        get => _oauthClientIdInput;
        set => SetProperty(ref _oauthClientIdInput, value);
    }

    public string OAuthClientSecretInput
    {
        get => _oauthClientSecretInput;
        set => SetProperty(ref _oauthClientSecretInput, value);
    }

    public bool IsSigningInDrive
    {
        get => _isSigningInDrive;
        private set
        {
            if (SetProperty(ref _isSigningInDrive, value))
            {
                ImportOAuthCredentialsCommand.RaiseCanExecuteChanged();
                SaveOAuthCredentialsCommand.RaiseCanExecuteChanged();
                SaveAndSignInOAuthCommand.RaiseCanExecuteChanged();
                SignInGoogleCommand.RaiseCanExecuteChanged();
                CancelSignInCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsDriveSignedIn
    {
        get => _isDriveSignedIn;
        private set
        {
            if (SetProperty(ref _isDriveSignedIn, value))
            {
                SignInGoogleCommand.RaiseCanExecuteChanged();
                SaveAndSignInOAuthCommand.RaiseCanExecuteChanged();
                SignOutGoogleCommand.RaiseCanExecuteChanged();
                RefreshDriveRecordingsCommand.RaiseCanExecuteChanged();
                UploadLocalRecordingCommand.RaiseCanExecuteChanged();
                RetryFailedBannerUploadCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string DriveAccountText
    {
        get => _driveAccountText;
        private set => SetProperty(ref _driveAccountText, value);
    }

    public bool IsLoadingDriveList
    {
        get => _isLoadingDriveList;
        private set
        {
            if (SetProperty(ref _isLoadingDriveList, value))
            {
                RefreshDriveRecordingsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool AutoUploadToDrive
    {
        get => _autoUploadToDrive;
        set => SetProperty(ref _autoUploadToDrive, value);
    }

    public bool RemoveLocalAfterUpload
    {
        get => _removeLocalAfterUpload;
        set => SetProperty(ref _removeLocalAfterUpload, value);
    }

    public bool IsDriveTabSelected
    {
        get => _isDriveTabSelected;
        set
        {
            if (SetProperty(ref _isDriveTabSelected, value))
            {
                OnPropertyChanged(nameof(IsLocalTabSelected));
            }
        }
    }

    public bool IsLocalTabSelected => !IsDriveTabSelected;

    public string LocalTabTitle => $"Local Files ({LocalRecordings.Count})";
    public string DriveTabTitle => $"My Recordings • Drive ({DriveRecordings.Count})";

    public bool IsUploadInProgress
    {
        get => _isUploadInProgress;
        private set
        {
            if (SetProperty(ref _isUploadInProgress, value))
            {
                SignOutGoogleCommand.RaiseCanExecuteChanged();
                UploadLocalRecordingCommand.RaiseCanExecuteChanged();
                RetryFailedBannerUploadCommand.RaiseCanExecuteChanged();
                CancelActiveUploadCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ActiveUploadTitle
    {
        get => _activeUploadTitle;
        private set => SetProperty(ref _activeUploadTitle, value);
    }

    public double ActiveUploadPercent
    {
        get => _activeUploadPercent;
        private set => SetProperty(ref _activeUploadPercent, value);
    }

    public string ActiveUploadBytesText
    {
        get => _activeUploadBytesText;
        private set => SetProperty(ref _activeUploadBytesText, value);
    }

    public bool HasFailedUploadBanner
    {
        get => _hasFailedUploadBanner;
        private set => SetProperty(ref _hasFailedUploadBanner, value);
    }

    public string FailedUploadMessage
    {
        get => _failedUploadMessage;
        private set => SetProperty(ref _failedUploadMessage, value);
    }

    public string? LatestShareLink
    {
        get => _latestShareLink;
        private set
        {
            if (SetProperty(ref _latestShareLink, value))
            {
                OnPropertyChanged(nameof(HasLatestShareBanner));
            }
        }
    }

    public bool HasLatestShareBanner => !string.IsNullOrWhiteSpace(_latestShareLink);

    public string LatestSharedFileName
    {
        get => _latestSharedFileName;
        private set => SetProperty(ref _latestSharedFileName, value);
    }

    public string CopyBannerButtonText
    {
        get => _copyBannerButtonText;
        private set => SetProperty(ref _copyBannerButtonText, value);
    }

    public RecordingWorkflowState WorkflowState
    {
        get => _workflowState;
        private set
        {
            if (SetProperty(ref _workflowState, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(IsCountingDown));
                OnPropertyChanged(nameof(IsRecording));
                OnPropertyChanged(nameof(IsPaused));
                OnPropertyChanged(nameof(IsSessionActive));
                OnPropertyChanged(nameof(PauseResumeButtonText));
                OnPropertyChanged(nameof(FloatingStatusBadgeText));
                OnPropertyChanged(nameof(CanControlLiveWebcam));
                OnPropertyChanged(nameof(PreviewWebcamVisible));

                RefreshDevicesCommand.RaiseCanExecuteChanged();
                StartRecordingCommand.RaiseCanExecuteChanged();
                CancelCountdownCommand.RaiseCanExecuteChanged();
                PauseOrResumeCommand.RaiseCanExecuteChanged();
                StopRecordingCommand.RaiseCanExecuteChanged();
                ChangeOutputFolderCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsIdle => WorkflowState == RecordingWorkflowState.Idle;
    public bool IsCountingDown => WorkflowState == RecordingWorkflowState.CountingDown;
    public bool IsRecording => WorkflowState == RecordingWorkflowState.Recording;
    public bool IsPaused => WorkflowState == RecordingWorkflowState.Paused;
    public bool IsSessionActive => IsRecording || IsPaused;
    public bool CanControlLiveWebcam => IsSessionActive && _recordingService.HasActiveWebcamSession;

    public string PauseResumeButtonText => IsPaused ? "Resume" : "Pause";
    public string FloatingStatusBadgeText => IsPaused ? "PAUSED" : "REC";

    public int CountdownRemaining
    {
        get => _countdownRemaining;
        private set => SetProperty(ref _countdownRemaining, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    public bool HasNoLocalRecordings => LocalRecordings.Count == 0;
    public bool HasNoDriveRecordings => IsDriveSignedIn && !IsLoadingDriveList && DriveRecordings.Count == 0;

    private void RefreshOAuthCredentialsStatus()
    {
        var loaded = _oauthConfigService.TryLoadCredentials(out _);
        HasOAuthCredentials = loaded != null;
        if (loaded != null)
        {
            OAuthClientIdInput = loaded.Secrets.ClientId;
            OAuthClientSecretInput = loaded.Secrets.ClientSecret;
            OAuthCredentialsHint = $"OAuth configured ({Path.GetFileName(loaded.SourceFilePath)} • Git-excluded)";
        }
        else
        {
            OAuthCredentialsHint = "Optional: Click 'Setup in App' to paste your Google OAuth Client ID & Secret (or import JSON).";
        }
    }

    private void SaveOAuthFromInputs()
    {
        try
        {
            var saved = _oauthConfigService.SaveClientCredentials(OAuthClientIdInput, OAuthClientSecretInput);
            RefreshOAuthCredentialsStatus();
            IsOAuthSetupOpen = false;
            SetStatus($"Saved Google OAuth credentials to {saved.SourceFilePath} (excluded from Git).", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    private async Task SaveAndSignInOAuthAsync()
    {
        try
        {
            var saved = _oauthConfigService.SaveClientCredentials(OAuthClientIdInput, OAuthClientSecretInput);
            RefreshOAuthCredentialsStatus();
            IsOAuthSetupOpen = false;
            SetStatus($"Saved OAuth credentials to {Path.GetFileName(saved.SourceFilePath)}. Starting Google Sign-In...", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
            return;
        }

        await SignInGoogleAsync();
    }

    private void ImportOAuthCredentials()
    {
        string? jsonFile = _uiCoordinator?.PickJsonFile();
        if (string.IsNullOrWhiteSpace(jsonFile))
            return;

        try
        {
            var imported = _oauthConfigService.ImportCredentialsFile(jsonFile);
            RefreshOAuthCredentialsStatus();
            IsOAuthSetupOpen = false;
            SetStatus($"Imported OAuth credentials to {imported.SourceFilePath} (excluded from Git).", isError: false);
        }
        catch (Exception ex)
        {
            RefreshOAuthCredentialsStatus();
            SetStatus($"Invalid OAuth credentials file: {ex.Message}", isError: true);
        }
    }

    private async Task SignInGoogleAsync()
    {
        RefreshOAuthCredentialsStatus();
        if (!HasOAuthCredentials)
        {
            IsOAuthSetupOpen = true;
            SetStatus("Paste your Google Desktop OAuth Client ID & Secret below (or click Import JSON) to sign in.", isError: false);
            return;
        }

        _signInCts?.Cancel();
        _signInCts?.Dispose();
        _signInCts = new CancellationTokenSource();

        IsSigningInDrive = true;
        SetStatus("Opening system browser for Google OAuth sign-in (drive.file scope only)...", isError: false);

        try
        {
            await _driveService.SignInInteractiveAsync(_signInCts.Token);
            IsDriveSignedIn = _driveService.IsSignedIn;
            DriveAccountText = _driveService.SignedInAccountSummary;
            SetStatus($"Signed in to Google Drive ({DriveAccountText}) • Token encrypted with Windows DPAPI", isError: false);
            await RefreshDriveRecordingsAsync();
        }
        catch (OperationCanceledException)
        {
            SetStatus("Google Drive sign-in cancelled.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Google sign-in failed: {ex.Message}", isError: true);
        }
        finally
        {
            IsSigningInDrive = false;
        }
    }

    private async Task SignOutGoogleAsync()
    {
        await _driveService.SignOutAsync();
        IsDriveSignedIn = false;
        DriveAccountText = "Not signed in";
        DriveRecordings.Clear();
        LatestShareLink = null;
        HasFailedUploadBanner = false;
        OnPropertyChanged(nameof(DriveTabTitle));
        OnPropertyChanged(nameof(HasNoDriveRecordings));
        IsDriveTabSelected = false;
        SetStatus("Signed out of Google Drive and cleared DPAPI-encrypted token.", isError: false);
    }

    public async Task RefreshDriveRecordingsAsync()
    {
        if (!IsDriveSignedIn)
            return;

        IsLoadingDriveList = true;
        try
        {
            var items = await _driveService.ListPastRecordingsAsync();
            DriveRecordings.Clear();
            foreach (var item in items)
            {
                DriveRecordings.Add(item);
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Could not list 'My Recordings' from Google Drive: {ex.Message}", isError: true);
        }
        finally
        {
            IsLoadingDriveList = false;
            OnPropertyChanged(nameof(DriveTabTitle));
            OnPropertyChanged(nameof(HasNoDriveRecordings));
        }
    }

    private async Task UploadLocalRecordingAsync(LocalRecordingItem item)
    {
        if (!IsDriveSignedIn || IsUploadInProgress)
            return;

        if (!File.Exists(item.FilePath))
        {
            SetStatus($"Local file not found: {item.FilePath}", isError: true);
            RefreshLocalRecordings();
            return;
        }

        _uploadCts?.Cancel();
        _uploadCts?.Dispose();
        _uploadCts = new CancellationTokenSource();

        _activeOrFailedUploadItem = item;
        HasFailedUploadBanner = false;
        LatestShareLink = null;

        item.HasUploadError = false;
        item.IsUploading = true;
        item.UploadProgressPercent = 0;
        item.UploadStatusText = item.ResumableSessionUri != null
            ? "Resuming interrupted Drive upload..."
            : "Starting resumable upload to 'My Recordings'...";

        IsUploadInProgress = true;
        ActiveUploadTitle = $"Uploading {item.FileName} to \"My Recordings\"...";
        ActiveUploadPercent = 0;
        ActiveUploadBytesText = $"0.0 MB / {FormatMegabytes(item.SizeBytes)}";
        SetStatus($"Uploading {item.FileName} to Google Drive ('My Recordings')...", isError: false);

        var progressReporter = new Progress<DriveUploadProgressInfo>(info =>
        {
            ActiveUploadPercent = info.Percent;
            ActiveUploadBytesText = $"{FormatMegabytes(info.BytesSent)} / {FormatMegabytes(info.TotalBytes)} ({info.Percent:F0}%)";
            item.UploadProgressPercent = info.Percent;
            item.UploadStatusText = $"Uploading... {info.Percent:F0}% ({FormatMegabytes(info.BytesSent)} / {FormatMegabytes(info.TotalBytes)})";
        });

        DriveUploadResult result = await _driveService.UploadAndShareRecordingAsync(
            item.FilePath,
            item.ResumableSessionUri,
            progressReporter,
            _uploadCts.Token);

        IsUploadInProgress = false;
        item.IsUploading = false;

        if (result.Succeeded && result.DriveItem != null)
        {
            item.ResumableSessionUri = null;
            item.HasUploadError = false;
            item.IsUploaded = true;
            item.UploadProgressPercent = 100;
            item.ShareLink = result.DriveItem.WebViewLink;
            item.UploadStatusText = "Uploaded to 'My Recordings' • Shareable link active";

            // Insert at top of DriveRecordings
            var existing = DriveRecordings.FirstOrDefault(d => d.FileId == result.DriveItem.FileId);
            if (existing != null)
                DriveRecordings.Remove(existing);
            DriveRecordings.Insert(0, result.DriveItem);
            OnPropertyChanged(nameof(DriveTabTitle));
            OnPropertyChanged(nameof(HasNoDriveRecordings));

            LatestSharedFileName = result.DriveItem.Name;
            LatestShareLink = result.DriveItem.WebViewLink;
            CopyBannerButtonText = "📋 Copy link";

            // Keep the local file until upload succeeds; only remove after confirmed upload if user enabled auto-cleanup
            if (RemoveLocalAfterUpload)
            {
                try
                {
                    _localRecordingsService.DeleteRecording(item.FilePath);
                    LocalRecordings.Remove(item);
                    OnPropertyChanged(nameof(LocalTabTitle));
                    OnPropertyChanged(nameof(HasNoLocalRecordings));
                }
                catch
                {
                    // Keep item in list if local file is currently open in a media player
                }
            }

            IsDriveTabSelected = true;
            SetStatus($"Uploaded '{result.DriveItem.Name}' to Google Drive ('My Recordings') with link sharing enabled!", isError: false);
        }
        else
        {
            // Local file is strictly preserved on disk for retry!
            item.ResumableSessionUri = result.ResumableSessionUri;
            item.HasUploadError = true;
            item.UploadStatusText = result.WasCancelled
                ? "Upload cancelled • Local file kept (click Retry to resume)"
                : $"Upload failed: {result.ErrorMessage} • Local file kept";

            HasFailedUploadBanner = true;
            FailedUploadMessage = result.WasCancelled
                ? $"Upload of '{item.FileName}' was cancelled. Local file is safely kept — click Retry to resume."
                : $"Upload failed ({result.ErrorMessage}). Local file is safely kept — click Retry.";

            RetryFailedBannerUploadCommand.RaiseCanExecuteChanged();
            SetStatus(FailedUploadMessage, isError: !result.WasCancelled);
        }
    }

    private async void CopyShareLink(object? param)
    {
        string? url = param switch
        {
            string s => s,
            DriveRecordingItem d => d.WebViewLink,
            LocalRecordingItem l => l.ShareLink,
            _ => LatestShareLink
        };

        if (string.IsNullOrWhiteSpace(url))
            return;

        _uiCoordinator?.CopyToClipboard(url);
        SetStatus("Shareable Google Drive link copied to clipboard!", isError: false);

        if (string.Equals(url, LatestShareLink, StringComparison.OrdinalIgnoreCase))
        {
            CopyBannerButtonText = "✓ Copied!";
            await Task.Delay(2200);
            CopyBannerButtonText = "📋 Copy link";
        }
    }

    private static void OpenShareLink(object? param)
    {
        string? url = param switch
        {
            string s => s,
            DriveRecordingItem d => d.WebViewLink,
            LocalRecordingItem l => l.ShareLink,
            _ => null
        };

        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch error
        }
    }

    private async Task CommitDriveRenameAsync(object? param)
    {
        if (param is not DriveRecordingItem item || item.IsBusy)
            return;

        item.IsBusy = true;
        try
        {
            string updatedName = await _driveService.RenameFileAsync(item.FileId, item.Name, item.EditableName);
            item.Name = updatedName;
            item.IsRenaming = false;
            SetStatus($"Renamed Google Drive recording to '{updatedName}'", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Drive rename failed: {ex.Message}", isError: true);
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private async Task TurnOffDriveSharingAsync(object? param)
    {
        if (param is not DriveRecordingItem item || item.IsBusy)
            return;

        item.IsBusy = true;
        try
        {
            await _driveService.TurnOffSharingAsync(item.FileId);
            item.IsSharedAnyone = false;
            if (string.Equals(LatestShareLink, item.WebViewLink, StringComparison.OrdinalIgnoreCase))
            {
                LatestShareLink = null;
            }
            SetStatus($"Turned off public link sharing for '{item.Name}' (now Private).", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not turn off sharing: {ex.Message}", isError: true);
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private async Task EnableDriveSharingAsync(object? param)
    {
        if (param is not DriveRecordingItem item || item.IsBusy)
            return;

        item.IsBusy = true;
        try
        {
            await _driveService.ApplyAnyoneSharingAsync(item.FileId);
            item.IsSharedAnyone = true;
            _uiCoordinator?.CopyToClipboard(item.WebViewLink);
            SetStatus($"Re-enabled link sharing for '{item.Name}' and copied link to clipboard.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not enable sharing: {ex.Message}", isError: true);
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private async Task DeleteDriveRecordingAsync(object? param)
    {
        if (param is not DriveRecordingItem item || item.IsBusy)
            return;

        if (_uiCoordinator != null && !_uiCoordinator.ConfirmDelete($"'{item.Name}' from Google Drive ('My Recordings')"))
            return;

        item.IsBusy = true;
        try
        {
            await _driveService.DeleteFileAsync(item.FileId);
            DriveRecordings.Remove(item);
            if (string.Equals(LatestShareLink, item.WebViewLink, StringComparison.OrdinalIgnoreCase))
            {
                LatestShareLink = null;
            }
            OnPropertyChanged(nameof(DriveTabTitle));
            OnPropertyChanged(nameof(HasNoDriveRecordings));
            SetStatus($"Deleted '{item.Name}' from Google Drive.", isError: false);
        }
        catch (Exception ex)
        {
            item.IsBusy = false;
            SetStatus($"Could not delete from Google Drive: {ex.Message}", isError: true);
        }
    }

    public void RefreshDevices()
    {
        string? prevMon = SelectedMonitor?.DeviceName;
        string? prevMic = SelectedMicrophone?.DeviceName;
        bool prevMicWasNone = SelectedMicrophone?.IsNone == true;
        string? prevLoop = SelectedSystemAudioOutput?.DeviceName;
        string? prevCam = SelectedCamera?.DeviceName;
        bool prevCamWasOff = SelectedCamera?.IsOff == true;

        Monitors.Clear();
        foreach (var m in _deviceService.GetMonitors())
            Monitors.Add(m);
        SelectedMonitor = Monitors.FirstOrDefault(m => m.DeviceName == prevMon)
            ?? Monitors.FirstOrDefault(m => m.IsPrimary)
            ?? Monitors.FirstOrDefault();

        Microphones.Clear();
        foreach (var mic in _deviceService.GetMicrophones())
            Microphones.Add(mic);
        SelectedMicrophone = prevMicWasNone
            ? MicrophoneItem.None
            : (Microphones.FirstOrDefault(m => !m.IsNone && m.DeviceName == prevMic)
                ?? Microphones.FirstOrDefault(m => m.IsDefault)
                ?? Microphones.FirstOrDefault(m => !m.IsNone)
                ?? MicrophoneItem.None);

        SystemAudioOutputs.Clear();
        foreach (var lb in _deviceService.GetSystemAudioOutputs())
            SystemAudioOutputs.Add(lb);
        SelectedSystemAudioOutput = SystemAudioOutputs.FirstOrDefault(l => l.DeviceName == prevLoop)
            ?? SystemAudioOutputs.FirstOrDefault(l => l.IsDefault)
            ?? SystemAudioOutputs.FirstOrDefault();

        Cameras.Clear();
        foreach (var cam in _deviceService.GetCameras())
            Cameras.Add(cam);

        var firstRealCam = Cameras.FirstOrDefault(c => !c.IsOff);
        if (firstRealCam != null)
        {
            _lastSelectedRealCamera ??= firstRealCam;
        }

        if (prevCamWasOff || firstRealCam == null)
        {
            SelectedCamera = CameraItem.Off;
        }
        else
        {
            SelectedCamera = Cameras.FirstOrDefault(c => !c.IsOff && c.DeviceName == prevCam) ?? firstRealCam;
        }
    }

    public void RefreshLocalRecordings()
    {
        var existingStates = LocalRecordings.ToDictionary(x => x.FilePath, StringComparer.OrdinalIgnoreCase);

        LocalRecordings.Clear();
        foreach (var item in _localRecordingsService.LoadRecordings(OutputDirectory))
        {
            if (existingStates.TryGetValue(item.FilePath, out var prev))
            {
                item.IsUploaded = prev.IsUploaded;
                item.ShareLink = prev.ShareLink;
                item.HasUploadError = prev.HasUploadError;
                item.ResumableSessionUri = prev.ResumableSessionUri;
                item.UploadStatusText = prev.UploadStatusText;
                item.UploadProgressPercent = prev.UploadProgressPercent;
            }
            LocalRecordings.Add(item);
        }
        OnPropertyChanged(nameof(HasNoLocalRecordings));
        OnPropertyChanged(nameof(LocalTabTitle));
    }

    private async Task StartRecordingFlowAsync()
    {
        if (!IsIdle || SelectedMonitor == null)
            return;

        var monitor = SelectedMonitor;

        if (SelectedCountdownSeconds > 0)
        {
            _countdownCts?.Cancel();
            _countdownCts?.Dispose();
            _countdownCts = new CancellationTokenSource();
            var token = _countdownCts.Token;

            WorkflowState = RecordingWorkflowState.CountingDown;
            CountdownRemaining = SelectedCountdownSeconds;
            SetStatus($"Starting recording in {CountdownRemaining}s... (Press Esc to cancel)", isError: false);
            _uiCoordinator?.ShowCountdown(monitor);

            try
            {
                while (CountdownRemaining > 0)
                {
                    await Task.Delay(1000, token);
                    CountdownRemaining--;
                    if (CountdownRemaining > 0)
                    {
                        SetStatus($"Starting recording in {CountdownRemaining}s... (Press Esc to cancel)", isError: false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                _uiCoordinator?.CloseCountdown();
                WorkflowState = RecordingWorkflowState.Idle;
                SetStatus("Countdown cancelled.", isError: false);
                return;
            }
            finally
            {
                _uiCoordinator?.CloseCountdown();
            }
        }

        _uiCoordinator?.PrepareMainWindowForRecording(MinimizeOnRecord);
        await Task.Delay(90);

        string outputPath = _localRecordingsService.BuildNewRecordingFilePath(OutputDirectory);
        _currentRecordingPath = outputPath;

        string? cameraDevice = IsWebcamEnabled
            ? (SelectedCamera is { IsOff: false } ? SelectedCamera.DeviceName : _lastSelectedRealCamera?.DeviceName)
            : null;

        var config = new RecordingStartConfig
        {
            OutputFilePath = outputPath,
            Monitor = monitor,
            MicrophoneDeviceName = SelectedMicrophone is { IsNone: false } ? SelectedMicrophone.DeviceName : null,
            CaptureSystemAudio = CaptureSystemAudio,
            LoopbackDeviceName = SelectedSystemAudioOutput?.DeviceName,
            EnableWebcam = IsWebcamEnabled && !string.IsNullOrWhiteSpace(cameraDevice),
            CameraDeviceName = cameraDevice,
            WebcamPosition = WebcamPosition,
            WebcamHeightPixels = WebcamHeightPixels,
            Framerate = 30,
            Quality = 75,
            UseHardwareEncoding = UseHardwareEncoding
        };

        try
        {
            ElapsedText = "00:00";
            WorkflowState = RecordingWorkflowState.Recording;
            _uiCoordinator?.ShowFloatingControlBar(monitor);
            _uiTimer.Start();

            _recordingService.StartRecording(config);
            OnPropertyChanged(nameof(CanControlLiveWebcam));
            SetStatus($"Recording to {Path.GetFileName(outputPath)} (Fragmented MP4)...", isError: false);
        }
        catch (Exception ex)
        {
            _uiTimer.Stop();
            _uiCoordinator?.CloseFloatingControlBar();
            _uiCoordinator?.RestoreMainWindowAfterRecording();
            WorkflowState = RecordingWorkflowState.Idle;
            SetStatus($"Could not start recording: {ex.Message}", isError: true);
        }
    }

    public void CancelCountdown()
    {
        if (IsCountingDown)
        {
            _countdownCts?.Cancel();
        }
    }

    private void TogglePauseOrResume()
    {
        if (IsRecording)
        {
            _recordingService.Pause();
        }
        else if (IsPaused)
        {
            _recordingService.Resume();
        }
    }

    private void StopRecording()
    {
        if (IsRecording || IsPaused)
        {
            WorkflowState = RecordingWorkflowState.Finalizing;
            SetStatus("Finalizing fragmented MP4 recording...", isError: false);
            _recordingService.Stop();
        }
    }

    private void OnGlobalStartOrStop(object? sender, EventArgs e)
    {
        RunOnUi(() =>
        {
            if (IsCountingDown)
            {
                CancelCountdown();
            }
            else if (IsRecording || IsPaused)
            {
                StopRecording();
            }
            else if (IsIdle && StartRecordingCommand.CanExecute(null))
            {
                StartRecordingCommand.Execute(null);
            }
        });
    }

    private void ToggleWebcamPosition()
    {
        WebcamPosition = WebcamPosition == WebcamPosition.BottomLeft
            ? WebcamPosition.BottomRight
            : WebcamPosition.BottomLeft;
    }

    private void ApplySizePresetFromParameter(object? param)
    {
        string key = param?.ToString() ?? "Medium";
        WebcamHeightPixels = key.ToLowerInvariant() switch
        {
            "small" => SmallPresetPx,
            "large" => LargePresetPx,
            _ => MediumPresetPx
        };
    }

    private void CycleWebcamSize()
    {
        WebcamHeightPixels = WebcamSizePreset switch
        {
            WebcamSizePreset.Small => MediumPresetPx,
            WebcamSizePreset.Medium => LargePresetPx,
            _ => SmallPresetPx
        };
    }

    private void PushLiveWebcamUpdateIfActive()
    {
        if (IsSessionActive && _recordingService.HasActiveWebcamSession)
        {
            _recordingService.TryUpdateWebcamLive(IsWebcamEnabled, WebcamPosition, WebcamHeightPixels);
        }
    }

    private void ChangeOutputFolder()
    {
        string? chosen = _uiCoordinator?.PickFolder(OutputDirectory);
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            OutputDirectory = chosen;
            SetStatus($"Output directory set to {chosen}", isError: false);
        }
    }

    private void CommitLocalRename(object? param)
    {
        if (param is not LocalRecordingItem item)
            return;

        try
        {
            string newPath = _localRecordingsService.RenameRecording(item.FilePath, item.EditableName);
            item.FilePath = newPath;
            item.FileName = Path.GetFileName(newPath);
            item.IsRenaming = false;
            SetStatus($"Renamed local recording to {item.FileName}", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, isError: true);
        }
    }

    private void DeleteLocalRecording(object? param)
    {
        if (param is not LocalRecordingItem item)
            return;

        if (_uiCoordinator != null && !_uiCoordinator.ConfirmDelete($"local file '{item.FileName}' from disk"))
            return;

        try
        {
            _localRecordingsService.DeleteRecording(item.FilePath);
            LocalRecordings.Remove(item);
            OnPropertyChanged(nameof(HasNoLocalRecordings));
            OnPropertyChanged(nameof(LocalTabTitle));
            SetStatus($"Deleted local file {item.FileName}", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Failed to delete file: {ex.Message}", isError: true);
        }
    }

    private void OnRecorderStatusChanged(object? sender, RecorderStatus status)
    {
        RunOnUi(() =>
        {
            switch (status)
            {
                case RecorderStatus.Recording:
                    WorkflowState = RecordingWorkflowState.Recording;
                    SetStatus($"Recording in progress • {Path.GetFileName(_currentRecordingPath)}", isError: false);
                    break;
                case RecorderStatus.Paused:
                    WorkflowState = RecordingWorkflowState.Paused;
                    UpdateElapsedText();
                    SetStatus("Recording paused • Press Resume or Ctrl+Shift+P to continue", isError: false);
                    break;
                case RecorderStatus.Finishing:
                    WorkflowState = RecordingWorkflowState.Finalizing;
                    break;
            }
        });
    }

    private void OnRecorderCompleted(object? sender, string filePath)
    {
        RunOnUi(async () =>
        {
            _uiTimer.Stop();
            UpdateElapsedText();
            _uiCoordinator?.CloseFloatingControlBar();
            _uiCoordinator?.RestoreMainWindowAfterRecording();

            if (!IsWebcamEnabled && SelectedCamera is { IsOff: false })
            {
                _suppressCameraSync = true;
                SelectedCamera = CameraItem.Off;
                _suppressCameraSync = false;
            }

            WorkflowState = RecordingWorkflowState.Idle;
            RefreshLocalRecordings();

            string savedName = Path.GetFileName(filePath);
            SetStatus($"Saved locally: {savedName} ({ElapsedText})", isError: false);

            // Auto-upload to Google Drive "My Recordings" if signed in and auto-upload is enabled
            if (IsDriveSignedIn && AutoUploadToDrive && !IsUploadInProgress)
            {
                var newlySavedItem = LocalRecordings.FirstOrDefault(r =>
                    string.Equals(r.FilePath, filePath, StringComparison.OrdinalIgnoreCase));

                if (newlySavedItem != null)
                {
                    await UploadLocalRecordingAsync(newlySavedItem);
                }
            }
            else
            {
                IsDriveTabSelected = false;
            }
        });
    }

    private void OnRecorderFailed(object? sender, string error)
    {
        RunOnUi(() =>
        {
            _uiTimer.Stop();
            _uiCoordinator?.CloseFloatingControlBar();
            _uiCoordinator?.RestoreMainWindowAfterRecording();
            WorkflowState = RecordingWorkflowState.Idle;
            RefreshLocalRecordings();

            if (UseHardwareEncoding && error.Contains("0xc00d36b5", StringComparison.OrdinalIgnoreCase))
            {
                UseHardwareEncoding = false;
                SetStatus("GPU encoder stalled (0xc00d36b5) — automatically switched to stable software H.264 encoding.", isError: true);
            }
            else
            {
                SetStatus($"Recording error: {error}", isError: true);
            }
        });
    }

    private void OnUiTimerTick(object? sender, EventArgs e) => UpdateElapsedText();

    private void UpdateElapsedText()
    {
        TimeSpan ts = _recordingService.Elapsed;
        ElapsedText = ts.TotalHours >= 1
            ? ts.ToString(@"hh\:mm\:ss")
            : ts.ToString(@"mm\:ss");
    }

    private static string FormatMegabytes(long bytes)
        => $"{bytes / (1024.0 * 1024.0):F1} MB";

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsErrorStatus = isError;
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    public void Dispose()
    {
        _uiTimer.Stop();
        _countdownCts?.Cancel();
        _countdownCts?.Dispose();
        _signInCts?.Cancel();
        _signInCts?.Dispose();
        _uploadCts?.Cancel();
        _uploadCts?.Dispose();
        _hotkeyService.Dispose();
        _recordingService.Dispose();
        _driveService.Dispose();
    }
}
