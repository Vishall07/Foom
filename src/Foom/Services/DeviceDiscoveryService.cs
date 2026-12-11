using Foom.Models;
using ScreenRecorderLib;

namespace Foom.Services;

public sealed class DeviceDiscoveryService
{
    public IReadOnlyList<MonitorItem> GetMonitors()
    {
        var results = new List<MonitorItem>();
        var displays = Recorder.GetDisplays() ?? [];

        int index = 1;
        foreach (var d in displays)
        {
            try
            {
                var meta = NativeMethods.GetDisplayMetadata(d.DeviceName);
                string baseName = !string.IsNullOrWhiteSpace(d.FriendlyName)
                    ? d.FriendlyName.Trim()
                    : (!string.IsNullOrWhiteSpace(meta.AdapterDescription)
                        ? meta.AdapterDescription
                        : $"Display {index}");

                string primaryTag = meta.IsPrimary ? " • Primary" : string.Empty;
                string label = $"{index}. {baseName} ({meta.Width}×{meta.Height}{primaryTag})";

                results.Add(new MonitorItem(
                    d.DeviceName,
                    label,
                    meta.Width,
                    meta.Height,
                    meta.Left,
                    meta.Top,
                    meta.IsPrimary));
                index++;
            }
            finally
            {
                d.Dispose();
            }
        }

        return results;
    }

    public IReadOnlyList<MicrophoneItem> GetMicrophones()
    {
        var results = new List<MicrophoneItem> { MicrophoneItem.None };
        var mics = Recorder.GetSystemAudioCaptureDevices() ?? [];

        foreach (var mic in mics)
        {
            try
            {
                string name = string.IsNullOrWhiteSpace(mic.FriendlyName) ? "Microphone" : mic.FriendlyName.Trim();
                string suffix = mic.IsDefaultDevice ? " (Default)" : string.Empty;
                results.Add(new MicrophoneItem(
                    mic.DeviceName,
                    $"{name}{suffix}",
                    IsNone: false,
                    IsDefault: mic.IsDefaultDevice));
            }
            finally
            {
                mic.Dispose();
            }
        }

        return results;
    }

    public IReadOnlyList<LoopbackItem> GetSystemAudioOutputs()
    {
        var results = new List<LoopbackItem>();
        var loopbacks = Recorder.GetSystemAudioLoopbackDevices() ?? [];

        foreach (var lb in loopbacks)
        {
            try
            {
                string name = string.IsNullOrWhiteSpace(lb.FriendlyName) ? "System Output" : lb.FriendlyName.Trim();
                string suffix = lb.IsDefaultDevice ? " (Default)" : string.Empty;
                results.Add(new LoopbackItem(
                    lb.DeviceName,
                    $"{name}{suffix}",
                    lb.IsDefaultDevice));
            }
            finally
            {
                lb.Dispose();
            }
        }

        return results;
    }

    public IReadOnlyList<CameraItem> GetCameras()
    {
        var results = new List<CameraItem> { CameraItem.Off };
        var cameras = Recorder.GetSystemVideoCaptureDevices() ?? [];

        foreach (var cam in cameras)
        {
            try
            {
                string name = string.IsNullOrWhiteSpace(cam.FriendlyName) ? "Webcam" : cam.FriendlyName.Trim();
                results.Add(new CameraItem(
                    cam.DeviceName,
                    name,
                    IsOff: false));
            }
            finally
            {
                cam.Dispose();
            }
        }

        return results;
    }
}
