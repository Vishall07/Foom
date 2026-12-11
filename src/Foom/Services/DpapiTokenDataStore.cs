using System.IO;
using System.Security.Cryptography;
using System.Text;
using Google.Apis.Json;
using Google.Apis.Util.Store;

namespace Foom.Services;

/// <summary>
/// Google.Apis IDataStore implementation that encrypts OAuth tokens at rest
/// using Windows DPAPI (ProtectedData with DataProtectionScope.CurrentUser).
/// </summary>
public sealed class DpapiTokenDataStore : IDataStore
{
    private static readonly byte[] ApplicationEntropy = Encoding.UTF8.GetBytes("Foom.GoogleDrive.OAuth.DPAPI.v1");
    private readonly string _storageDirectory;

    public DpapiTokenDataStore(string? subFolder = null, string? customBaseDirectory = null)
    {
        string baseDir = !string.IsNullOrWhiteSpace(customBaseDirectory)
            ? customBaseDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Foom");
        _storageDirectory = Path.Combine(baseDir, subFolder ?? "DriveAuthTokens");
    }

    public bool HasStoredKey(string key)
    {
        string filePath = GetTokenFilePath(key);
        return File.Exists(filePath);
    }

    public Task StoreAsync<T>(string key, T value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Key cannot be empty.", nameof(key));

        Directory.CreateDirectory(_storageDirectory);
        string serialized = NewtonsoftJsonSerializer.Instance.Serialize(value);
        byte[] plainBytes = Encoding.UTF8.GetBytes(serialized);
        byte[] encryptedBytes = ProtectedData.Protect(plainBytes, ApplicationEntropy, DataProtectionScope.CurrentUser);

        string filePath = GetTokenFilePath(key);
        File.WriteAllBytes(filePath, encryptedBytes);
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Key cannot be empty.", nameof(key));

        var tcs = new TaskCompletionSource<T>();
        string filePath = GetTokenFilePath(key);

        if (!File.Exists(filePath))
        {
            tcs.SetResult(default!);
            return tcs.Task;
        }

        try
        {
            byte[] encryptedBytes = File.ReadAllBytes(filePath);
            byte[] plainBytes = ProtectedData.Unprotect(encryptedBytes, ApplicationEntropy, DataProtectionScope.CurrentUser);
            string json = Encoding.UTF8.GetString(plainBytes);
            T obj = NewtonsoftJsonSerializer.Instance.Deserialize<T>(json);
            tcs.SetResult(obj);
        }
        catch (CryptographicException)
        {
            // Corrupted or moved from another Windows user profile; delete stale file so re-auth can succeed cleanly
            TryDeleteFile(filePath);
            tcs.SetResult(default!);
        }
        catch (Exception ex)
        {
            tcs.SetException(ex);
        }

        return tcs.Task;
    }

    public Task DeleteAsync<T>(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Key cannot be empty.", nameof(key));

        TryDeleteFile(GetTokenFilePath(key));
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        if (Directory.Exists(_storageDirectory))
        {
            foreach (string file in Directory.GetFiles(_storageDirectory, "*.dpapi"))
            {
                TryDeleteFile(file);
            }
        }

        return Task.CompletedTask;
    }

    private string GetTokenFilePath(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        string safeFileName = Convert.ToHexString(hash).ToLowerInvariant() + ".dpapi";
        return Path.Combine(_storageDirectory, safeFileName);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failure
        }
    }
}
