using Foom.Models;

namespace Foom.Services;

public interface IRecordingUiCoordinator
{
    void ShowCountdown(MonitorItem monitor);
    void CloseCountdown();
    void ShowFloatingControlBar(MonitorItem monitor);
    void CloseFloatingControlBar();
    void PrepareMainWindowForRecording(bool minimizeMainWindow);
    void RestoreMainWindowAfterRecording();
    bool ConfirmDelete(string itemDescription);
    string? PickFolder(string currentDirectory);
    string? PickJsonFile();
    void CopyToClipboard(string text);
}
