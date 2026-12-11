using System.IO;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;

namespace Foom.Services;

public sealed record LoadedOAuthCredentials(ClientSecrets Secrets, string SourceFilePath);

public sealed class OAuthConfigService
{
    public const string ConfigFileName = "google_oauth.json";

    public string AppDataConfigPath { get; }

    public OAuthConfigService()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string foomDir = Path.Combine(appData, "Foom");
        AppDataConfigPath = Path.Combine(foomDir, ConfigFileName);
    }

    /// <summary>
    /// Searches for google_oauth.json (or client_secret*.json) in:
    /// 1. Workspace / solution root (walking up from AppContext.BaseDirectory)
    /// 2. AppContext.BaseDirectory
    /// 3. %APPDATA%\Foom\google_oauth.json
    /// All candidate project paths are excluded from Git via .gitignore.
    /// </summary>
    public LoadedOAuthCredentials? TryLoadCredentials(out string diagnosticMessage)
    {
        foreach (string candidatePath in EnumerateCandidateFiles())
        {
            if (!File.Exists(candidatePath))
                continue;

            if (TryParseSecretsFile(candidatePath, out var secrets, out string parseError))
            {
                diagnosticMessage = $"Loaded OAuth credentials from {candidatePath}";
                return new LoadedOAuthCredentials(secrets!, candidatePath);
            }

            diagnosticMessage = $"Found {Path.GetFileName(candidatePath)}, but it is invalid: {parseError}";
            return null;
        }

        string preferredTarget = GetPreferredSavePath();
        diagnosticMessage = $"Missing {ConfigFileName}. Place your Desktop OAuth JSON at '{preferredTarget}' or click Import Credentials.";
        return null;
    }

    public LoadedOAuthCredentials SaveClientCredentials(string clientId, string clientSecret)
    {
        string cleanId = (clientId ?? string.Empty).Trim();
        string cleanSecret = (clientSecret ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(cleanId) || cleanId.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Please enter a valid Desktop OAuth Client ID.");

        if (string.IsNullOrWhiteSpace(cleanSecret) || cleanSecret.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Please enter a valid Desktop OAuth Client Secret.");

        var payload = new
        {
            installed = new
            {
                client_id = cleanId,
                client_secret = cleanSecret,
                auth_uri = "https://accounts.google.com/o/oauth2/auth",
                token_uri = "https://oauth2.googleapis.com/token",
                redirect_uris = new[] { "http://localhost" }
            }
        };

        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        string destinationPath = WriteJsonToPreferredConfigPath(json);

        return new LoadedOAuthCredentials(
            new ClientSecrets { ClientId = cleanId, ClientSecret = cleanSecret },
            destinationPath);
    }

    public LoadedOAuthCredentials ImportCredentialsFile(string selectedJsonFilePath)
    {
        if (!File.Exists(selectedJsonFilePath))
            throw new FileNotFoundException("Selected credentials file was not found.", selectedJsonFilePath);

        if (!TryParseSecretsFile(selectedJsonFilePath, out var secrets, out string error))
            throw new InvalidOperationException(error);

        string rawJson = File.ReadAllText(selectedJsonFilePath);
        string destinationPath = WriteJsonToPreferredConfigPath(rawJson);

        return new LoadedOAuthCredentials(secrets!, destinationPath);
    }

    private string WriteJsonToPreferredConfigPath(string jsonContent)
    {
        string destinationPath = GetPreferredSavePath();
        try
        {
            string? dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(destinationPath, jsonContent);
            return destinationPath;
        }
        catch (UnauthorizedAccessException)
        {
            // Fallback to %APPDATA%\Foom\google_oauth.json when running from read-only Program Files
            destinationPath = AppDataConfigPath;
            string? appDataDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(appDataDir))
                Directory.CreateDirectory(appDataDir);

            File.WriteAllText(destinationPath, jsonContent);
            return destinationPath;
        }
    }

    public string GetPreferredSavePath()
    {
        string? repoRoot = TryFindRepoRoot();
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            return Path.Combine(repoRoot, ConfigFileName);
        }

        return AppDataConfigPath;
    }

    private IEnumerable<string> EnumerateCandidateFiles()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? repoRoot = TryFindRepoRoot();
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            foreach (string p in EnumerateMatchingFilesInDirectory(repoRoot))
            {
                if (seen.Add(p)) yield return p;
            }
        }

        foreach (string p in EnumerateMatchingFilesInDirectory(AppContext.BaseDirectory))
        {
            if (seen.Add(p)) yield return p;
        }

        if (seen.Add(AppDataConfigPath))
            yield return AppDataConfigPath;
    }

    private static IEnumerable<string> EnumerateMatchingFilesInDirectory(string directory)
    {
        if (!Directory.Exists(directory))
            yield break;

        yield return Path.Combine(directory, ConfigFileName);

        string[] clientSecretFiles;
        try
        {
            clientSecretFiles = Directory.GetFiles(directory, "client_secret*.json", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            yield break;
        }

        foreach (string file in clientSecretFiles.OrderByDescending(File.GetLastWriteTimeUtc))
        {
            yield return file;
        }
    }

    private static string? TryFindRepoRoot()
    {
        foreach (string startPath in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(startPath) || !Directory.Exists(startPath))
                continue;

            DirectoryInfo? dir = new DirectoryInfo(startPath);
            for (int depth = 0; depth < 6 && dir != null; depth++)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Foom.sln")) ||
                    Directory.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        return null;
    }

    private static bool TryParseSecretsFile(string filePath, out ClientSecrets? secrets, out string error)
    {
        secrets = null;
        error = string.Empty;

        try
        {
            string json = File.ReadAllText(filePath);
            using var doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string? clientId = null;
            string? clientSecret = null;

            // Format 1: Standard Google Cloud Console Desktop JSON { "installed": { "client_id": "...", "client_secret": "..." } }
            if (root.TryGetProperty("installed", out JsonElement installed) && installed.ValueKind == JsonValueKind.Object)
            {
                clientId = TryReadString(installed, "client_id", "ClientId");
                clientSecret = TryReadString(installed, "client_secret", "ClientSecret");
            }
            else if (root.TryGetProperty("web", out JsonElement web) && web.ValueKind == JsonValueKind.Object)
            {
                error = "This OAuth credential is of type 'Web application'. Please create a 'Desktop app' OAuth Client ID in Google Cloud Console.";
                return false;
            }
            else
            {
                // Format 2: Flat JSON { "client_id": "...", "client_secret": "..." }
                clientId = TryReadString(root, "client_id", "ClientId");
                clientSecret = TryReadString(root, "client_secret", "ClientSecret");
            }

            if (string.IsNullOrWhiteSpace(clientId) ||
                clientId.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
            {
                error = "client_id is missing or still contains the example placeholder.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(clientSecret) ||
                clientSecret.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
            {
                error = "client_secret is missing or still contains the example placeholder.";
                return false;
            }

            secrets = new ClientSecrets
            {
                ClientId = clientId.Trim(),
                ClientSecret = clientSecret.Trim()
            };
            return true;
        }
        catch (JsonException jex)
        {
            error = $"Invalid JSON syntax ({jex.Message})";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string? TryReadString(JsonElement obj, string key1, string key2)
    {
        if (obj.TryGetProperty(key1, out JsonElement v1) && v1.ValueKind == JsonValueKind.String)
            return v1.GetString();
        if (obj.TryGetProperty(key2, out JsonElement v2) && v2.ValueKind == JsonValueKind.String)
            return v2.GetString();
        return null;
    }
}
