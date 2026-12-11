namespace Foom.Models;

public sealed class RecordingStartConfig
{
    public required string OutputFilePath { get; init; }
    public required MonitorItem Monitor { get; init; }
    public string? MicrophoneDeviceName { get; init; }
    public bool CaptureSystemAudio { get; init; } = true;
    public string? LoopbackDeviceName { get; init; }
    public bool EnableWebcam { get; init; }
    public string? CameraDeviceName { get; init; }
    public WebcamPosition WebcamPosition { get; init; } = WebcamPosition.BottomLeft;
    public int WebcamHeightPixels { get; init; } = 260;
    public int Framerate { get; init; } = 30;
    public int Quality { get; init; } = 75;
    public bool UseHardwareEncoding { get; init; } = false;
}
