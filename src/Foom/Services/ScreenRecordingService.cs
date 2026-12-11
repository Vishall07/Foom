using System.Diagnostics;
using Foom.Models;
using ScreenRecorderLib;

namespace Foom.Services;

public sealed class ScreenRecordingService : IDisposable
{
    private const int WebcamMarginPixels = 24;
    private const int HiddenOverlayOffset = -10000;

    private readonly object _sync = new();
    private readonly Stopwatch _activeStopwatch = new();

    private Recorder? _recorder;
    // CRITICAL: Keep RecorderOptions (and its C++/CLI RecordingSourceBase / AudioSourceBase / Overlay objects)
    // strongly rooted for the entire lifetime of _recorder so the .NET GC finalizer never closes native handles mid-recording.
    private RecorderOptions? _activeOptions;
    private VideoCaptureOverlay? _activeWebcamOverlay;
    private string? _activeOutputPath;
    private bool _stopRequestedWhileStarting;

    public event EventHandler<RecorderStatus>? StatusChanged;
    public event EventHandler<string>? RecordingCompleted;
    public event EventHandler<string>? RecordingFailed;

    public TimeSpan Elapsed => _activeStopwatch.Elapsed;

    public bool HasActiveWebcamSession
    {
        get
        {
            lock (_sync)
            {
                return _activeWebcamOverlay != null;
            }
        }
    }

    public RecorderStatus CurrentStatus
    {
        get
        {
            lock (_sync)
            {
                return _recorder?.Status ?? RecorderStatus.Idle;
            }
        }
    }

    public void StartRecording(RecordingStartConfig config)
    {
        lock (_sync)
        {
            CleanupRecorderUnsafe();

            _activeOutputPath = config.OutputFilePath;
            _stopRequestedWhileStarting = false;
            _activeStopwatch.Reset();

            var displaySource = new DisplayRecordingSource(config.Monitor.DeviceName)
            {
                IsCursorCaptureEnabled = true,
                IsBorderRequired = false,
                RecorderApi = RecorderApi.DesktopDuplication
            };

            var audioSources = new List<AudioSourceBase>();
            if (!string.IsNullOrWhiteSpace(config.MicrophoneDeviceName))
            {
                audioSources.Add(new CaptureAudioSource(config.MicrophoneDeviceName)
                {
                    IsAudioCaptureEnabled = true,
                    Volume = 1.0f
                });
            }

            if (config.CaptureSystemAudio)
            {
                LoopbackAudioSource? loopback = !string.IsNullOrWhiteSpace(config.LoopbackDeviceName)
                    ? new LoopbackAudioSource(config.LoopbackDeviceName)
                    : LoopbackAudioSource.Default;

                if (loopback != null)
                {
                    loopback.IsAudioCaptureEnabled = true;
                    loopback.Volume = 1.0f;
                    audioSources.Add(loopback);
                }
            }

            var overlays = new List<RecordingOverlayBase>();
            if (config.EnableWebcam && !string.IsNullOrWhiteSpace(config.CameraDeviceName))
            {
                _activeWebcamOverlay = new VideoCaptureOverlay(config.CameraDeviceName)
                {
                    AnchorPoint = ToAnchor(config.WebcamPosition),
                    Offset = new ScreenSize(WebcamMarginPixels, WebcamMarginPixels),
                    Size = new ScreenSize(0, MakeEven(config.WebcamHeightPixels)),
                    Stretch = StretchMode.Uniform
                };
                overlays.Add(_activeWebcamOverlay);
            }
            else
            {
                _activeWebcamOverlay = null;
            }

            var options = new RecorderOptions
            {
                SourceOptions = new SourceOptions
                {
                    RecordingSources = [displaySource]
                },
                OutputOptions = new OutputOptions
                {
                    RecorderMode = RecorderMode.Video,
                    Stretch = StretchMode.Uniform
                },
                VideoEncoderOptions = new VideoEncoderOptions
                {
                    Encoder = new H264VideoEncoder
                    {
                        // UnconstrainedVBR + Main profile is ScreenRecorderLib's most stable pipeline and avoids
                        // lookahead B-frame queue saturation (0xC00D36B5 / MF_E_NOTACCEPTING) on long recordings.
                        BitrateMode = H264BitrateControlMode.UnconstrainedVBR,
                        EncoderProfile = H264Profile.Main
                    },
                    Quality = Math.Clamp(config.Quality, 40, 100),
                    Bitrate = 5_000_000,
                    Framerate = Math.Clamp(config.Framerate, 15, 60),
                    // Software Media Foundation H.264 by default prevents GPU driver MFT 0xC00D36B5 stalls >30s
                    IsHardwareEncodingEnabled = config.UseHardwareEncoding,
                    IsThrottlingDisabled = false,
                    IsLowLatencyEnabled = false,
                    IsFixedFramerate = false,
                    // Crash-safe Fragmented MP4: writes independent playable fragments on the fly
                    IsFragmentedMp4Enabled = true,
                    IsMp4FastStartEnabled = false
                },
                AudioOptions = new AudioOptions
                {
                    IsAudioEnabled = audioSources.Count > 0,
                    Channels = AudioChannels.Stereo,
                    Bitrate = AudioBitrate.bitrate_160kbps,
                    AudioSources = audioSources
                },
                OverlayOptions = new OverLayOptions
                {
                    Overlays = overlays
                },
                MouseOptions = new MouseOptions
                {
                    IsMousePointerEnabled = true,
                    IsMouseClicksDetected = false
                }
            };

            _activeOptions = options;
            _recorder = Recorder.CreateRecorder(options);
            _recorder.OnStatusChanged += OnRecorderStatusChanged;
            _recorder.OnRecordingComplete += OnRecorderComplete;
            _recorder.OnRecordingFailed += OnRecorderFailed;

            _recorder.Record(config.OutputFilePath);
        }
    }

    public bool TryUpdateWebcamLive(bool visible, WebcamPosition position, int heightPixels)
    {
        lock (_sync)
        {
            if (_recorder == null || _activeWebcamOverlay == null)
                return false;

            if (_recorder.Status != RecorderStatus.Recording && _recorder.Status != RecorderStatus.Paused)
                return false;

            _activeWebcamOverlay.AnchorPoint = ToAnchor(position);
            _activeWebcamOverlay.Size = new ScreenSize(0, MakeEven(heightPixels));
            _activeWebcamOverlay.Offset = visible
                ? new ScreenSize(WebcamMarginPixels, WebcamMarginPixels)
                : new ScreenSize(HiddenOverlayOffset, HiddenOverlayOffset);

            try
            {
                return _recorder
                    .GetDynamicOptionsBuilder()
                    .SetUpdatedOverlay(_activeWebcamOverlay)
                    .Apply();
            }
            catch
            {
                return false;
            }
        }
    }

    public void Pause()
    {
        lock (_sync)
        {
            if (_recorder?.Status == RecorderStatus.Recording)
            {
                _recorder.Pause();
            }
        }
    }

    public void Resume()
    {
        lock (_sync)
        {
            if (_recorder?.Status == RecorderStatus.Paused)
            {
                _recorder.Resume();
            }
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (_recorder == null)
                return;

            if (_recorder.Status == RecorderStatus.Recording || _recorder.Status == RecorderStatus.Paused)
            {
                _activeStopwatch.Stop();
                _recorder.Stop();
            }
            else if (_recorder.Status == RecorderStatus.Idle)
            {
                _stopRequestedWhileStarting = true;
            }
        }
    }

    private void OnRecorderStatusChanged(object? sender, RecordingStatusEventArgs e)
    {
        switch (e.Status)
        {
            case RecorderStatus.Recording:
                bool stopImmediately;
                lock (_sync)
                {
                    stopImmediately = _stopRequestedWhileStarting;
                    _stopRequestedWhileStarting = false;
                }

                if (stopImmediately)
                {
                    Stop();
                    return;
                }

                _activeStopwatch.Start();
                break;
            case RecorderStatus.Paused:
            case RecorderStatus.Finishing:
            case RecorderStatus.Idle:
                _activeStopwatch.Stop();
                break;
        }

        StatusChanged?.Invoke(this, e.Status);
    }

    private void OnRecorderComplete(object? sender, RecordingCompleteEventArgs e)
    {
        _activeStopwatch.Stop();
        string completedPath = !string.IsNullOrWhiteSpace(e.FilePath)
            ? e.FilePath
            : (_activeOutputPath ?? string.Empty);

        // Let the native ScreenRecorderLib callback unwind and release the Media Foundation file handle first
        _ = Task.Run(async () =>
        {
            await Task.Delay(120).ConfigureAwait(false);
            lock (_sync)
            {
                CleanupRecorderUnsafe();
            }

            RecordingCompleted?.Invoke(this, completedPath);
        });
    }

    private void OnRecorderFailed(object? sender, RecordingFailedEventArgs e)
    {
        _activeStopwatch.Stop();
        string errorMessage = string.IsNullOrWhiteSpace(e.Error)
            ? "Screen recording failed due to an unexpected Media Foundation error."
            : e.Error;

        _ = Task.Run(async () =>
        {
            await Task.Delay(80).ConfigureAwait(false);
            lock (_sync)
            {
                CleanupRecorderUnsafe();
            }

            RecordingFailed?.Invoke(this, errorMessage);
        });
    }

    private void CleanupRecorderUnsafe()
    {
        if (_recorder != null)
        {
            _recorder.OnStatusChanged -= OnRecorderStatusChanged;
            _recorder.OnRecordingComplete -= OnRecorderComplete;
            _recorder.OnRecordingFailed -= OnRecorderFailed;
            try
            {
                _recorder.Dispose();
            }
            catch
            {
                // Ignore native disposal race
            }
            _recorder = null;
        }

        _activeWebcamOverlay = null;
        _activeOptions = null;
    }

    private static Anchor ToAnchor(WebcamPosition pos)
        => pos == WebcamPosition.BottomRight ? Anchor.BottomRight : Anchor.BottomLeft;

    private static int MakeEven(int value)
    {
        int clamped = Math.Clamp(value, 120, 640);
        return (clamped % 2 == 0) ? clamped : clamped + 1;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            CleanupRecorderUnsafe();
        }
    }
}
