using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Foom.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int HOTKEY_START_STOP = 9001;
    private const int HOTKEY_PAUSE_RESUME = 9002;
    private const int HOTKEY_MOVE_WEBCAM = 9003;
    private const int HOTKEY_TOGGLE_WEBCAM = 9004;

    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private readonly List<int> _registeredIds = [];

    public event EventHandler? StartOrStopPressed;
    public event EventHandler? PauseOrResumePressed;
    public event EventHandler? MoveWebcamPressed;
    public event EventHandler? ToggleWebcamPressed;

    public string RegistrationSummary { get; private set; } = string.Empty;

    public void Attach(Window window)
    {
        Detach();

        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT;

        var statuses = new List<string>();
        TryRegister(HOTKEY_START_STOP, mods, KeyInterop.VirtualKeyFromKey(Key.R), "Ctrl+Shift+R (Rec/Stop)", statuses);
        TryRegister(HOTKEY_PAUSE_RESUME, mods, KeyInterop.VirtualKeyFromKey(Key.P), "Ctrl+Shift+P (Pause)", statuses);
        TryRegister(HOTKEY_MOVE_WEBCAM, mods, KeyInterop.VirtualKeyFromKey(Key.M), "Ctrl+Shift+M (Cam Corner)", statuses);
        TryRegister(HOTKEY_TOGGLE_WEBCAM, mods, KeyInterop.VirtualKeyFromKey(Key.V), "Ctrl+Shift+V (Cam On/Off)", statuses);

        RegistrationSummary = statuses.Count == 4
            ? "Global hotkeys active: Ctrl+Shift+R (Start/Stop) • Ctrl+Shift+P (Pause/Resume) • Ctrl+Shift+M (Move Cam) • Ctrl+Shift+V (Toggle Cam)"
            : statuses.Count > 0
                ? "Active hotkeys: " + string.Join(" • ", statuses)
                : "Warning: Global hotkeys could not be registered (already in use by another app).";
    }

    private void TryRegister(int id, uint modifiers, int virtualKey, string label, List<string> statuses)
    {
        if (NativeMethods.RegisterHotKey(_hwnd, id, modifiers, (uint)virtualKey))
        {
            _registeredIds.Add(id);
            statuses.Add(label);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            switch (id)
            {
                case HOTKEY_START_STOP:
                    StartOrStopPressed?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case HOTKEY_PAUSE_RESUME:
                    PauseOrResumePressed?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case HOTKEY_MOVE_WEBCAM:
                    MoveWebcamPressed?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case HOTKEY_TOGGLE_WEBCAM:
                    ToggleWebcamPressed?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
            }
        }

        return IntPtr.Zero;
    }

    public void Detach()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (int id in _registeredIds)
            {
                NativeMethods.UnregisterHotKey(_hwnd, id);
            }
            _registeredIds.Clear();
        }

        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _hwnd = IntPtr.Zero;
    }

    public void Dispose() => Detach();
}
