using System.Diagnostics;
using System.IO;
using Foom.Models;

namespace Foom.Services;

public sealed class LocalRecordingsService
{
    public string DefaultOutputDirectory { get; }

    public LocalRecordingsService()
    {
        DefaultOutputDirectory = ResolveWritableOutputDirectory();
    }

    private static string ResolveWritableOutputDirectory()
    {
        var candidates = new List<string>();

        string videosDir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (!string.IsNullOrWhiteSpace(videosDir))
            candidates.Add(Path.Combine(videosDir, "Foom"));

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
            candidates.Add(Path.Combine(userProfile, "Videos", "Foom"));

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
            candidates.Add(Path.Combine(localAppData, "Foom", "Recordings"));

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "Recordings"));
        candidates.Add(Path.Combine(Path.GetTempPath(), "Foom", "Recordings"));

        foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            catch
            {
                // Try next writable location (e.g. if Windows Controlled Folder Access blocks Videos)
            }
        }

        return AppContext.BaseDirectory;
    }

    public string BuildNewRecordingFilePath(string directory)
    {
        Directory.CreateDirectory(directory);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        string candidate = Path.Combine(directory, $"Foom_{stamp}.mp4");
        int counter = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"Foom_{stamp}_{counter}.mp4");
            counter++;
        }

        return candidate;
    }

    public IReadOnlyList<LocalRecordingItem> LoadRecordings(string directory)
    {
        if (!Directory.Exists(directory))
            return [];

        var dirInfo = new DirectoryInfo(directory);
        return dirInfo
            .EnumerateFiles("*.mp4", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.CreationTimeUtc)
            .Select(f => new LocalRecordingItem(f.FullName, f.Name, f.Length, f.CreationTime))
            .ToList();
    }

    public void OpenFile(string filePath)
    {
        if (!File.Exists(filePath))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        });
    }

    public void RevealInExplorer(string filePath)
    {
        if (File.Exists(filePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{filePath}\"",
                UseShellExecute = true
            });
        }
        else if (Directory.Exists(filePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{filePath}\"",
                UseShellExecute = true
            });
        }
    }

    public string RenameRecording(string currentFilePath, string newNameWithoutExtension)
    {
        string cleanName = string.Join("_", newNameWithoutExtension.Trim().Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
            throw new InvalidOperationException("Please enter a valid file name.");

        string directory = Path.GetDirectoryName(currentFilePath) ?? DefaultOutputDirectory;
        string extension = Path.GetExtension(currentFilePath);
        if (string.IsNullOrWhiteSpace(extension))
            extension = ".mp4";

        string targetPath = Path.Combine(directory, cleanName + extension);
        if (string.Equals(currentFilePath, targetPath, StringComparison.OrdinalIgnoreCase))
            return currentFilePath;

        if (File.Exists(targetPath))
            throw new IOException($"A recording named '{cleanName}{extension}' already exists.");

        File.Move(currentFilePath, targetPath);
        return targetPath;
    }

    public void DeleteRecording(string filePath)
    {
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }
    }
}
