using System.IO;
using Foom.Models;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Drive.v3.Data;
using Google.Apis.Services;
using Google.Apis.Upload;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace Foom.Services;

public sealed record DriveUploadProgressInfo(
    double Percent,
    long BytesSent,
    long TotalBytes,
    UploadStatus Status,
    string? ErrorMessage);

public sealed record DriveUploadResult(
    bool Succeeded,
    DriveRecordingItem? DriveItem,
    Uri? ResumableSessionUri,
    string? ErrorMessage,
    bool WasCancelled);

public sealed class GoogleDriveService : IDisposable
{
    public const string MyRecordingsFolderName = "My Recordings";
    private const string TokenUserKey = "foom-drive-user";
    private const string ApplicationName = "Foom Screen Recorder";

    // Strictly request ONLY the drive.file scope
    private static readonly string[] Scopes = [DriveService.Scope.DriveFile];

    private readonly OAuthConfigService _oauthConfigService;
    private readonly DpapiTokenDataStore _tokenStore;

    private UserCredential? _credential;
    private DriveService? _driveService;
    private string? _cachedFolderId;

    public GoogleDriveService(OAuthConfigService oauthConfigService, DpapiTokenDataStore tokenStore)
    {
        _oauthConfigService = oauthConfigService;
        _tokenStore = tokenStore;
    }

    public bool IsSignedIn => _driveService != null && _credential != null;
    public string SignedInAccountSummary { get; private set; } = string.Empty;

    /// <summary>
    /// Silently restores an existing DPAPI-encrypted OAuth token on startup without opening a browser.
    /// </summary>
    public async Task<bool> TrySilentRestoreSessionAsync(CancellationToken ct = default)
    {
        var loaded = _oauthConfigService.TryLoadCredentials(out _);
        if (loaded == null)
            return false;

        if (!_tokenStore.HasStoredKey(TokenUserKey))
            return false;

        var existingToken = await _tokenStore.GetAsync<TokenResponse>(TokenUserKey).ConfigureAwait(false);
        if (existingToken == null || string.IsNullOrWhiteSpace(existingToken.RefreshToken) && string.IsNullOrWhiteSpace(existingToken.AccessToken))
            return false;

        try
        {
            await AuthorizeCoreAsync(loaded.Secrets, ct).ConfigureAwait(false);
            return IsSignedIn;
        }
        catch
        {
            CleanupService();
            return false;
        }
    }

    /// <summary>
    /// Runs desktop OAuth 2.0 via the system browser using LocalServerCodeReceiver and only the drive.file scope.
    /// Tokens are persisted encrypted with Windows DPAPI.
    /// </summary>
    public async Task SignInInteractiveAsync(CancellationToken ct = default)
    {
        var loaded = _oauthConfigService.TryLoadCredentials(out string diagnostic);
        if (loaded == null)
            throw new InvalidOperationException(diagnostic);

        await AuthorizeCoreAsync(loaded.Secrets, ct).ConfigureAwait(false);
    }

    private async Task AuthorizeCoreAsync(ClientSecrets secrets, CancellationToken ct)
    {
        CleanupService();

        var codeReceiver = new LocalServerCodeReceiver();
        _credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            secrets,
            Scopes,
            TokenUserKey,
            ct,
            _tokenStore,
            codeReceiver).ConfigureAwait(false);

        _driveService = new DriveService(new BaseClientService.Initializer
        {
            HttpClientInitializer = _credential,
            ApplicationName = ApplicationName
        });

        SignedInAccountSummary = await TryFetchAccountDisplayAsync(_driveService, ct).ConfigureAwait(false);
    }

    public async Task SignOutAsync()
    {
        var cred = _credential;
        CleanupService();

        if (cred != null)
        {
            try
            {
                await cred.RevokeTokenAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Ignore network errors while revoking; local DPAPI store is always wiped below
            }
        }

        await _tokenStore.ClearAsync().ConfigureAwait(false);
    }

    private static async Task<string> TryFetchAccountDisplayAsync(DriveService service, CancellationToken ct)
    {
        try
        {
            var aboutReq = service.About.Get();
            aboutReq.Fields = "user(displayName,emailAddress)";
            var about = await aboutReq.ExecuteAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(about?.User?.EmailAddress))
            {
                return !string.IsNullOrWhiteSpace(about.User.DisplayName)
                    ? $"{about.User.DisplayName} ({about.User.EmailAddress})"
                    : about.User.EmailAddress;
            }
        }
        catch
        {
            // Fallback if about.get is unavailable
        }

        return "Connected to Google Drive";
    }

    public async Task<string> EnsureMyRecordingsFolderIdAsync(CancellationToken ct = default)
    {
        DriveService service = RequireService();

        if (!string.IsNullOrWhiteSpace(_cachedFolderId))
        {
            try
            {
                var checkReq = service.Files.Get(_cachedFolderId);
                checkReq.Fields = "id, trashed";
                var existing = await checkReq.ExecuteAsync(ct).ConfigureAwait(false);
                if (existing != null && existing.Trashed != true)
                    return _cachedFolderId;
            }
            catch
            {
                _cachedFolderId = null;
            }
        }

        var listReq = service.Files.List();
        listReq.Q = $"mimeType = 'application/vnd.google-apps.folder' and name = '{MyRecordingsFolderName}' and trashed = false";
        listReq.Fields = "files(id, name)";
        listReq.Spaces = "drive";
        listReq.PageSize = 5;

        var listResp = await listReq.ExecuteAsync(ct).ConfigureAwait(false);
        var folder = listResp.Files?.FirstOrDefault();
        if (folder != null && !string.IsNullOrWhiteSpace(folder.Id))
        {
            _cachedFolderId = folder.Id;
            return _cachedFolderId;
        }

        var folderMetadata = new DriveFile
        {
            Name = MyRecordingsFolderName,
            MimeType = "application/vnd.google-apps.folder"
        };

        var createReq = service.Files.Create(folderMetadata);
        createReq.Fields = "id, name";
        var created = await createReq.ExecuteAsync(ct).ConfigureAwait(false);

        _cachedFolderId = created.Id;
        return _cachedFolderId;
    }

    /// <summary>
    /// Uploads a local MP4 file into "My Recordings" using Google Drive's chunked resumable upload protocol,
    /// supporting session resumption on retry, then sets permission type="anyone", role="reader", allowFileDiscovery=false.
    /// </summary>
    public async Task<DriveUploadResult> UploadAndShareRecordingAsync(
        string localFilePath,
        Uri? previousResumableSessionUri,
        IProgress<DriveUploadProgressInfo>? progress,
        CancellationToken ct = default)
    {
        if (!System.IO.File.Exists(localFilePath))
        {
            return new DriveUploadResult(false, null, null, "Local recording file does not exist.", false);
        }

        DriveService service = RequireService();
        Uri? capturedSessionUri = previousResumableSessionUri;

        try
        {
            string folderId = await EnsureMyRecordingsFolderIdAsync(ct).ConfigureAwait(false);

            await using var fileStream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            long totalBytes = fileStream.Length;

            var metadata = new DriveFile
            {
                Name = Path.GetFileName(localFilePath),
                Parents = [folderId]
            };

            var uploadReq = service.Files.Create(metadata, fileStream, "video/mp4");
            uploadReq.Fields = "id, name, size, createdTime, webViewLink";
            // 512 KB chunks (2 * 256 KB minimum) so progress updates smoothly even on short recordings
            uploadReq.ChunkSize = ResumableUpload.MinimumChunkSize * 2;

            uploadReq.UploadSessionData += sessionData =>
            {
                if (sessionData?.UploadUri != null)
                {
                    capturedSessionUri = sessionData.UploadUri;
                }
            };

            uploadReq.ProgressChanged += up =>
            {
                double pct = totalBytes > 0
                    ? Math.Clamp((double)up.BytesSent / totalBytes * 100.0, 0.0, 100.0)
                    : 0.0;

                if (up.Status == UploadStatus.Completed)
                    pct = 100.0;

                progress?.Report(new DriveUploadProgressInfo(
                    pct,
                    up.BytesSent,
                    totalBytes,
                    up.Status,
                    up.Exception?.Message));
            };

            IUploadProgress finalProgress;
            if (previousResumableSessionUri != null)
            {
                finalProgress = await uploadReq.ResumeAsync(previousResumableSessionUri, ct).ConfigureAwait(false);
                if (finalProgress.Status == UploadStatus.Failed && !ct.IsCancellationRequested)
                {
                    // Session URI may have expired; reset stream and start a fresh resumable session automatically
                    capturedSessionUri = null;
                    fileStream.Position = 0;
                    finalProgress = await uploadReq.UploadAsync(ct).ConfigureAwait(false);
                }
            }
            else
            {
                finalProgress = await uploadReq.UploadAsync(ct).ConfigureAwait(false);
            }

            if (finalProgress.Status != UploadStatus.Completed || uploadReq.ResponseBody == null)
            {
                bool cancelled = ct.IsCancellationRequested || finalProgress.Exception is OperationCanceledException;
                string errMsg = cancelled
                    ? "Upload cancelled."
                    : (finalProgress.Exception?.Message ?? "Resumable upload did not complete.");

                return new DriveUploadResult(false, null, capturedSessionUri, errMsg, cancelled);
            }

            DriveFile uploaded = uploadReq.ResponseBody;

            // Set share permission: type = "anyone", role = "reader", allowFileDiscovery = false
            await ApplyAnyoneLinkPermissionAsync(service, uploaded.Id, ct).ConfigureAwait(false);

            // Fetch full metadata including canonical webViewLink and permissions
            var getReq = service.Files.Get(uploaded.Id);
            getReq.Fields = "id, name, size, createdTime, webViewLink, permissions(id, type, role, allowFileDiscovery)";
            DriveFile refreshed = await getReq.ExecuteAsync(ct).ConfigureAwait(false);

            DriveRecordingItem item = MapDriveFile(refreshed);
            item.IsSharedAnyone = true;

            return new DriveUploadResult(true, item, null, null, false);
        }
        catch (OperationCanceledException)
        {
            return new DriveUploadResult(false, null, capturedSessionUri, "Upload cancelled.", true);
        }
        catch (Exception ex)
        {
            return new DriveUploadResult(false, null, capturedSessionUri, ex.Message, false);
        }
    }

    public async Task ApplyAnyoneSharingAsync(string fileId, CancellationToken ct = default)
    {
        DriveService service = RequireService();
        await ApplyAnyoneLinkPermissionAsync(service, fileId, ct).ConfigureAwait(false);
    }

    private static async Task ApplyAnyoneLinkPermissionAsync(DriveService service, string fileId, CancellationToken ct)
    {
        var permission = new Permission
        {
            Type = "anyone",
            Role = "reader",
            AllowFileDiscovery = false
        };

        var permReq = service.Permissions.Create(permission, fileId);
        permReq.Fields = "id, type, role, allowFileDiscovery";
        await permReq.ExecuteAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DriveRecordingItem>> ListPastRecordingsAsync(CancellationToken ct = default)
    {
        DriveService service = RequireService();
        string folderId = await EnsureMyRecordingsFolderIdAsync(ct).ConfigureAwait(false);

        var listReq = service.Files.List();
        listReq.Q = $"'{folderId}' in parents and trashed = false and mimeType != 'application/vnd.google-apps.folder'";
        listReq.OrderBy = "createdTime desc";
        listReq.PageSize = 100;
        listReq.Spaces = "drive";
        listReq.Fields = "files(id, name, size, createdTime, webViewLink, permissions(id, type, role, allowFileDiscovery))";

        var resp = await listReq.ExecuteAsync(ct).ConfigureAwait(false);
        if (resp.Files == null || resp.Files.Count == 0)
            return [];

        return resp.Files.Select(MapDriveFile).ToList();
    }

    public async Task<string> RenameFileAsync(string fileId, string currentName, string newNameWithoutOrWithExt, CancellationToken ct = default)
    {
        DriveService service = RequireService();

        string trimmed = newNameWithoutOrWithExt.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new InvalidOperationException("File name cannot be empty.");

        string currentExt = Path.GetExtension(currentName);
        if (string.IsNullOrWhiteSpace(currentExt))
            currentExt = ".mp4";

        string finalName = trimmed.EndsWith(currentExt, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + currentExt;

        var updateMeta = new DriveFile { Name = finalName };
        var req = service.Files.Update(updateMeta, fileId);
        req.Fields = "id, name";
        var updated = await req.ExecuteAsync(ct).ConfigureAwait(false);
        return updated.Name ?? finalName;
    }

    public async Task TurnOffSharingAsync(string fileId, CancellationToken ct = default)
    {
        DriveService service = RequireService();

        var listPermReq = service.Permissions.List(fileId);
        listPermReq.Fields = "permissions(id, type, role)";
        var permList = await listPermReq.ExecuteAsync(ct).ConfigureAwait(false);

        if (permList?.Permissions == null)
            return;

        foreach (var perm in permList.Permissions)
        {
            if (string.Equals(perm.Type, "anyone", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(perm.Id))
            {
                await service.Permissions.Delete(fileId, perm.Id).ExecuteAsync(ct).ConfigureAwait(false);
            }
        }
    }

    public async Task DeleteFileAsync(string fileId, CancellationToken ct = default)
    {
        DriveService service = RequireService();
        await service.Files.Delete(fileId).ExecuteAsync(ct).ConfigureAwait(false);
    }

    private static DriveRecordingItem MapDriveFile(DriveFile f)
    {
        string link = !string.IsNullOrWhiteSpace(f.WebViewLink)
            ? f.WebViewLink
            : $"https://drive.google.com/file/d/{f.Id}/view?usp=sharing";

        bool sharedAnyone = f.Permissions?.Any(p =>
            string.Equals(p.Type, "anyone", StringComparison.OrdinalIgnoreCase)) ?? false;

        DateTime created = f.CreatedTimeDateTimeOffset?.UtcDateTime ?? DateTime.UtcNow;

        return new DriveRecordingItem(
            f.Id,
            f.Name ?? "Recording.mp4",
            f.Size ?? 0L,
            created,
            link,
            sharedAnyone);
    }

    private DriveService RequireService()
        => _driveService ?? throw new InvalidOperationException("Not signed in to Google Drive.");

    private void CleanupService()
    {
        _cachedFolderId = null;
        SignedInAccountSummary = string.Empty;
        _credential = null;
        if (_driveService != null)
        {
            _driveService.Dispose();
            _driveService = null;
        }
    }

    public void Dispose() => CleanupService();
}
