namespace Foom.Models;

public enum WebcamPosition
{
    BottomLeft,
    BottomRight
}

public enum WebcamSizePreset
{
    Small,
    Medium,
    Large,
    Custom
}

public enum RecordingWorkflowState
{
    Idle,
    CountingDown,
    Recording,
    Paused,
    Finalizing
}

public sealed record MonitorItem(
    string DeviceName,
    string DisplayLabel,
    int PixelWidth,
    int PixelHeight,
    int LeftPx,
    int TopPx,
    bool IsPrimary)
{
    public override string ToString() => DisplayLabel;
}

public sealed record MicrophoneItem(
    string? DeviceName,
    string DisplayLabel,
    bool IsNone,
    bool IsDefault)
{
    public static MicrophoneItem None { get; } = new(null, "None (Mute Microphone)", IsNone: true, IsDefault: false);
    public override string ToString() => DisplayLabel;
}

public sealed record LoopbackItem(
    string? DeviceName,
    string DisplayLabel,
    bool IsDefault)
{
    public override string ToString() => DisplayLabel;
}

public sealed record CameraItem(
    string? DeviceName,
    string DisplayLabel,
    bool IsOff)
{
    public static CameraItem Off { get; } = new(null, "Off (No Camera)", IsOff: true);
    public override string ToString() => DisplayLabel;
}
