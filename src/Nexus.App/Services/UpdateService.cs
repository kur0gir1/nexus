using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Nexus.App.Services;

public sealed record UpdateRelease(string Tag, Version Version, string InstallerUrl, string ChecksumUrl,
    long InstallerBytes, string NotesUrl);

public static class UpdateService
{
    public const string ReleasesApi = "https://api.github.com/repos/kur0gir1/nexus/releases?per_page=10";
    private const string InstallerAssetName = "NEXUS-Setup-win-x64.exe";
    private const string ChecksumAssetName = "NEXUS-Setup-win-x64.exe.sha256";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NEXUS", CurrentVersionString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static Version CurrentVersion()
    {
        var v = typeof(UpdateService).Assembly.GetName().Version;
        return v == null ? new Version(0, 11, 1) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static string CurrentVersionString()
    {
        var v = CurrentVersion();
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public static bool TryParseTagVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string clean = tag.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        var parts = clean.Split('.');
        if (parts.Length is < 2 or > 3) return false;
        if (!int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor)) return false;
        int patch = 0;
        if (parts.Length == 3 && !int.TryParse(parts[2], out patch)) return false;
        if (major < 0 || minor < 0 || patch < 0) return false;
        version = new Version(major, minor, patch);
        return true;
    }

    public static bool IsAllowedDownloadUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ParseExpectedSha256(string? content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        foreach (var raw in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var tokens = raw.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) continue;
            string hex = tokens[0].Trim();
            if (hex.Length != 64 || !hex.All(Uri.IsHexDigit)) continue;
            if (tokens.Length == 1 || tokens[^1].TrimStart('*').Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return hex.ToUpperInvariant();
        }
        return null;
    }

    public static UpdateRelease? ParseLatestRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        UpdateRelease? best = null;
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            string? tag = rel.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            if (!TryParseTagVersion(tag, out var ver)) continue;
            if (!rel.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;

            string? installerUrl = null, checksumUrl = null;
            long installerBytes = 0;
            foreach (var asset in assets.EnumerateArray())
            {
                string? name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (!IsAllowedDownloadUrl(url)) continue;
                if (string.Equals(name, InstallerAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    installerUrl = url;
                    installerBytes = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long sz) ? sz : 0;
                }
                else if (string.Equals(name, ChecksumAssetName, StringComparison.OrdinalIgnoreCase)
                    || (checksumUrl == null && string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)))
                {
                    checksumUrl = url;
                }
            }
            if (installerUrl == null || checksumUrl == null) continue;
            string notesUrl = rel.TryGetProperty("html_url", out var html) ? html.GetString() ?? "" : "";
            var candidate = new UpdateRelease(tag!, ver, installerUrl, checksumUrl, installerBytes, notesUrl);
            if (best == null || candidate.Version > best.Version) best = candidate;
        }
        return best;
    }

    public static async Task<(bool Ok, UpdateRelease? Update, string Message)> CheckAsync(CancellationToken token)
    {
        try
        {
            using var rsp = await Http.GetAsync(ReleasesApi, token);
            if (rsp.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (false, null, "No public GitHub releases found (the repository may be private).");
            if (!rsp.IsSuccessStatusCode)
                return (false, null, $"GitHub Releases returned HTTP {(int)rsp.StatusCode}.");

            string json = await rsp.Content.ReadAsStringAsync(token);
            var latest = ParseLatestRelease(json);
            var current = CurrentVersion();
            if (latest == null)
                return (true, null, $"Current version v{CurrentVersionString()}. No installer release published yet.");
            if (latest.Version <= current)
            {
                AppLog.Current.Write("Update", $"Checked updates: up to date at v{CurrentVersionString()} (latest {latest.Tag})");
                return (true, null, $"NEXUS is up to date (v{CurrentVersionString()}).");
            }
            AppLog.Current.Write("Update", $"Update available: {latest.Tag} (current v{CurrentVersionString()})");
            return (true, latest, $"Update available: {latest.Tag} ({ViewModels.Dashboard.Size(latest.InstallerBytes > 0 ? (ulong)latest.InstallerBytes : null)})");
        }
        catch (OperationCanceledException) { return (false, null, "Update check cancelled."); }
        catch (Exception) { return (false, null, "Could not reach GitHub Releases. Check your internet connection."); }
    }

    public static async Task<(bool Ok, string? InstallerPath, string Message)> DownloadVerifiedAsync(
        UpdateRelease release, CancellationToken token, IProgress<(double Percent, long Downloaded, long Total)>? progress = null)
    {
        if (!IsAllowedDownloadUrl(release.InstallerUrl) || !IsAllowedDownloadUrl(release.ChecksumUrl))
            return (false, null, "Refused untrusted update download URL.");

        string dir = Path.Combine(Path.GetTempPath(), $"nexus-update-{release.Version.Major}.{release.Version.Minor}.{release.Version.Build}");
        Directory.CreateDirectory(dir);
        string dest = Path.Combine(dir, InstallerAssetName);
        try
        {
            string sumText = await Http.GetStringAsync(release.ChecksumUrl, token);
            string? expected = ParseExpectedSha256(sumText, InstallerAssetName);
            if (expected == null) return (false, null, "Release checksum file did not contain a valid SHA-256 hash.");

            using (var rsp = await Http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, token))
            {
                rsp.EnsureSuccessStatusCode();
                long total = rsp.Content.Headers.ContentLength ?? release.InstallerBytes;
                await using var stream = await rsp.Content.ReadAsStreamAsync(token);
                await using var file = File.Create(dest);
                var buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, token)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), token);
                    received += read;
                    double pct = total > 0 ? Math.Clamp(received * 100.0 / total, 0, 100) : 0;
                    progress?.Report((pct, received, total));
                }
            }

            string actual;
            await using (var verify = File.OpenRead(dest))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(verify, token));

            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(dest);
                AppLog.Current.Write("Update", $"SHA-256 mismatch for {release.Tag}; deleted download");
                return (false, null, "Downloaded installer failed SHA-256 verification and was deleted.");
            }
            AppLog.Current.Write("Update", $"Verified installer {release.Tag} (SHA-256 {actual[..12]}…)");
            return (true, dest, $"Verified {release.Tag} (SHA-256 {actual[..12]}…).");
        }
        catch (OperationCanceledException)
        {
            if (File.Exists(dest)) File.Delete(dest);
            return (false, null, "Update download cancelled.");
        }
        catch (Exception)
        {
            if (File.Exists(dest)) File.Delete(dest);
            return (false, null, "Could not download the update installer.");
        }
    }

    public static string BuildSilentUpdateArgs(string? installedDir)
    {
        string dirArg = !string.IsNullOrWhiteSpace(installedDir)
            ? $" /DIR=\"{installedDir.TrimEnd('\\')}\""
            : "";
        return $"/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /update=1{dirArg}";
    }

    public static void LaunchInstaller(string installerPath)
    {
        if (!File.Exists(installerPath)) throw new FileNotFoundException("Installer not found.", installerPath);
        string? currentDir = Path.GetDirectoryName(Environment.ProcessPath);
        string? targetDir = !string.IsNullOrEmpty(currentDir) && File.Exists(Path.Combine(currentDir, "unins000.exe"))
            ? currentDir : null;
        string args = BuildSilentUpdateArgs(targetDir);
        AppLog.Current.Write("Update", $"Starting silent in-place update via {Path.GetFileName(installerPath)}");
        Process.Start(new ProcessStartInfo(installerPath, args) { UseShellExecute = true });
    }
}
