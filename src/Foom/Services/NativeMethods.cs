using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenRecorderLib;

namespace Foom.Services;

public static class NativeMethods
{
    public const int WM_HOTKEY = 0x0312;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    public const uint WDA_NONE = 0x00000000;
    public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011; // Windows 10 2004+ and Windows 11

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(
        string? lpDevice,
        uint iDevNum,
        ref DISPLAY_DEVICE lpDisplayDevice,
        uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(
        string lpszDeviceName,
        int iModeNum,
        ref DEVMODE lpDevMode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
    }

    /// <summary>
    /// Excludes a WPF window from appearing in screen recordings while keeping it visible on the physical monitor.
    /// Uses both ScreenRecorderLib's helper and Win32 WDA_EXCLUDEFROMCAPTURE.
    /// </summary>
    public static bool ExcludeWindowFromCapture(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        if (hwnd == IntPtr.Zero)
            return false;

        bool srlResult = false;
        try
        {
            srlResult = Recorder.SetExcludeFromCapture(hwnd, true);
        }
        catch
        {
            // Fall through to direct Win32 API call
        }

        bool win32Result = SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
        return srlResult || win32Result;
    }

    public static (int Width, int Height, int Left, int Top, bool IsPrimary, string AdapterDescription) GetDisplayMetadata(string deviceName)
    {
        int width = 1920, height = 1080, left = 0, top = 0;
        bool isPrimary = false;
        string description = string.Empty;

        var dm = new DEVMODE();
        dm.dmSize = (ushort)Marshal.SizeOf<DEVMODE>();
        if (EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref dm))
        {
            width = (int)dm.dmPelsWidth;
            height = (int)dm.dmPelsHeight;
            left = dm.dmPositionX;
            top = dm.dmPositionY;
            if (left == 0 && top == 0)
                isPrimary = true;
        }

        for (uint i = 0; i < 16; i++)
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevices(null, i, ref dd, 0))
                break;

            if (string.Equals(dd.DeviceName?.Trim(), deviceName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                if ((dd.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0)
                    isPrimary = true;

                // Try fetching the monitor's own friendly name first, fallback to adapter string
                var monitorDd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (EnumDisplayDevices(deviceName, 0, ref monitorDd, 0) && !string.IsNullOrWhiteSpace(monitorDd.DeviceString))
                {
                    description = monitorDd.DeviceString.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(dd.DeviceString))
                {
                    description = dd.DeviceString.Trim();
                }
                break;
            }
        }

        return (width, height, left, top, isPrimary, description);
    }

    /// <summary>
    /// Converts physical screen pixel coordinates into WPF device-independent units (DIPs) using a reference Visual.
    /// </summary>
    public static Rect PhysicalPixelsToDip(Visual? referenceVisual, int leftPx, int topPx, int widthPx, int heightPx)
    {
        if (referenceVisual != null)
        {
            var source = PresentationSource.FromVisual(referenceVisual);
            if (source?.CompositionTarget != null)
            {
                Matrix transform = source.CompositionTarget.TransformFromDevice;
                Point topLeft = transform.Transform(new Point(leftPx, topPx));
                Point bottomRight = transform.Transform(new Point(leftPx + widthPx, topPx + heightPx));
                return new Rect(topLeft, bottomRight);
            }
        }

        return new Rect(leftPx, topPx, widthPx, heightPx);
    }
}
