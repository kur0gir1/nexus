using Microsoft.Win32;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Nexus.App.Services;

public sealed record DiscoveredGame(string Title, string Source, string ExecutablePath, string? Artwork = null)
{
    public string Identity { get; } = TrackedGame.Key(ExecutablePath);
    public DiscoveredGame? Client { get; init; }
}

// One scanner per operation. Never execute a target, follow a junction or fetch online metadata.
public sealed partial class GameScanner(CancellationToken token)
{
    private readonly Dictionary<string, DiscoveredGame> found = new();
    private int remaining = 50_000;
    public DiscoveredGame[] Results => found.Values.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToArray();

    public static Task<DiscoveredGame[]> ScanAsync(CancellationToken token, string? folder = null) => Task.Run(() =>
    {
        var scanner = new GameScanner(token);
        if (folder == null) scanner.ScanInstalled();
        else scanner.ScanFolder(folder);
        token.ThrowIfCancellationRequested();
        return scanner.Results;
    }, token);

    private void ScanInstalled()
    {
        var steam = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
        };
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string path)
                steam.Add(path.Replace('/', '\\'));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        foreach (string path in steam) ScanSteam(path);
        ScanEpic(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests"));

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            token.ThrowIfCancellationRequested();
            string root = drive.Name;
            ScanCollection(Path.Combine(root, "XboxGames"), "Xbox");
            ScanCollection(Path.Combine(root, "Riot Games"), "Riot Games");
            ScanCollection(Path.Combine(root, "HoYoPlay", "games"), "HoYoPlay");
            ScanCollection(Path.Combine(root, "Program Files", "HoYoPlay", "games"), "HoYoPlay");
            ScanCollection(Path.Combine(root, "GOG Games"), "GOG");
            ScanCollection(Path.Combine(root, "Program Files", "EA Games"), "EA");
            ScanCollection(Path.Combine(root, "Program Files (x86)", "Ubisoft", "Ubisoft Game Launcher", "games"), "Ubisoft");
            foreach (string dir in new[] { "Games", "Gamer" })
                ScanCollection(Path.Combine(root, dir), "Local", requireGameMarker: true);
        }
    }

    // Reject UNC, device paths, mapped drives and reparse points in any component, including manifest paths.
    public static bool IsLocal(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || !Path.IsPathFullyQualified(path)
            || path.AsSpan(2).Contains(':')) return false;
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (new DriveInfo(full[..3]).DriveType != DriveType.Fixed) return false;
            for (int i = 3; i <= full.Length; i++)
            {
                if (i < full.Length && full[i] != '\\') continue;
                if ((File.GetAttributes(full[..i]) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    private string[] Entries(string root, string pattern, bool directories, int limit = 512)
    {
        token.ThrowIfCancellationRequested();
        if (remaining <= 0 || found.Count >= 256 || !IsLocal(root)) return [];
        var result = new List<string>();
        try
        {
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline, IgnoreInaccessible = true };
            var entries = directories ? Directory.EnumerateDirectories(root, pattern, options) : Directory.EnumerateFiles(root, pattern, options);
            foreach (string path in entries)
            {
                token.ThrowIfCancellationRequested();
                result.Add(path);
                if (--remaining <= 0 || result.Count >= limit) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result.ToArray();
    }

    private static string Read(string path)
    {
        if (!IsLocal(path)) return "";
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 2_097_152) return "";
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private static string? RelativeTarget(string root, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':') ||
            relative.Split('\\', '/').Contains("..") || relative.Contains('\0')) return null;
        string path = Path.Combine(root, relative);
        return IsLocal(path) ? Path.GetFullPath(path) : null;
    }

    private void Add(string title, string source, string? path, string? art = null, DiscoveredGame? client = null)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 160 || title.Any(char.IsControl) || path == null ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || IsHelperExecutable(Path.GetFileName(path)) ||
            found.Count >= 256 || !IsLocal(path) || !File.Exists(path)) return;
        var game = new DiscoveredGame(title.Trim(), source, Path.GetFullPath(path), art) { Client = client };
        found.TryAdd(game.Identity, game);
    }

    public void ScanSteam(string root)
    {
        string vdf = Read(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
        var libraries = VdfPathRegex().Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\"))
            .Prepend(root).Distinct(StringComparer.OrdinalIgnoreCase).Take(32);
        foreach (string lib in libraries)
        {
            string apps = Path.Combine(lib, "steamapps");
            foreach (string acf in Entries(apps, "appmanifest_*.acf", false))
            {
                string data = Read(acf);
                string title = AcfField(data, "name");
                string id = AcfField(data, "appid");
                if (title.Length == 0 || !uint.TryParse(id, out _) ||
                    (int.TryParse(AcfField(data, "StateFlags"), out int flags) && (flags & 4) == 0) ||
                    ContainsAny(title, "Steamworks", "Proton Experimental", "Redistributable", "Dedicated Server", "SteamVR", "Wallpaper Engine", "Source SDK")) continue;
                string? dir = RelativeTarget(Path.Combine(apps, "common"), AcfField(data, "installdir"));
                if (dir == null) continue;
                string? exe = Pick(dir, title);
                if (exe == null) continue;
                string cache = Path.Combine(root, "appcache", "librarycache");
                string? art = Entries(Path.Combine(cache, id), "*", true, 24)
                    .Select(d => Path.Combine(d, "library_header.jpg")).Append(Path.Combine(cache, id + "_header.jpg"))
                    .FirstOrDefault(IsLocal);
                Add(title, "Steam", exe, art);
            }
        }
    }

    public void ScanEpic(string manifests)
    {
        foreach (string item in Entries(manifests, "*.item", false))
        {
            try
            {
                using var doc = JsonDocument.Parse(Read(item));
                var root = doc.RootElement;
                string? Field(string name) => root.TryGetProperty(name, out var value) ? value.GetString() : null;
                if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True) continue;
                string? dir = Field("InstallLocation"), title = Field("DisplayName");
                if (dir == null || title == null || !IsLocal(dir) || ContainsAny(title, "Unreal Engine", "Epic Online Services")) continue;
                string? exe = RelativeTarget(dir, Field("LaunchExecutable"));
                if (exe == null || IsHelperExecutable(Path.GetFileName(exe)) || Path.GetDirectoryName(exe) == Path.TrimEndingDirectorySeparator(dir))
                {
                    string? candidate = Pick(dir, title);
                    if (exe == null || IsHelperExecutable(Path.GetFileName(exe)) || IsShipping(candidate)) exe = candidate;
                }
                Add(title, "Epic Games", exe);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        }
    }

    public void ScanFolder(string root)
    {
        token.ThrowIfCancellationRequested();
        if (!IsLocal(root) || !Directory.Exists(root) || Path.GetPathRoot(root) == Path.TrimEndingDirectorySeparator(root))
            throw new ArgumentException("Select a local games folder.");
        if (Entries(root, "*.exe", false).Any(f => !IsHelperExecutable(Path.GetFileName(f))))
            Add(Friendly(Path.GetFileName(root)), "Local", Pick(root, Path.GetFileName(root)));
        else ScanCollection(root, "Local");
    }

    public void ScanCollection(string root, string source, bool requireGameMarker = false)
    {
        foreach (string dir in Entries(root, "*", true))
        {
            string title = Path.GetFileName(dir);
            if (ContainsAny(title, "Riot Client", "Riot Vanguard", "GameSave", "Redist", "Launcher", "AntiCheat")) continue;
            string content = source == "Xbox" ? RelativeTarget(dir, "Content") ?? dir : dir;
            string? exe = source == "Xbox" ? XboxTarget(content) : null;
            exe ??= Pick(content, title);
            if (exe == null) continue;
            string parent = Path.GetDirectoryName(exe)!;
            bool unity = IsLocal(Path.Combine(parent, Path.GetFileNameWithoutExtension(exe) + "_Data"));
            if (requireGameMarker && !unity && !IsShipping(exe)) continue;
            if (unity && source == "Local") title = Path.GetFileName(parent);
            // Older versions registered Riot clients. Match by exact path hash
            // for display only, without redirecting playtime or power profiles.
            string? clientPath = source == "Riot Games" ? title switch
            {
                "League of Legends" => RelativeTarget(dir, "LeagueClient.exe"),
                "Teamfight Tactics" => RelativeTarget(dir, @"Live\TFTClient.exe"),
                _ => null
            } : null;
            var client = clientPath != null && File.Exists(clientPath) && !clientPath.Equals(exe, StringComparison.OrdinalIgnoreCase)
                ? new DiscoveredGame(title, "Riot client", clientPath) : null;
            Add(Friendly(title), source, exe, client: client);
        }
    }

    private static string Friendly(string title) => title switch
    {
        "ZenlessZoneZero Game" => "Zenless Zone Zero",
        "Genshin Impact game" => "Genshin Impact",
        "Star Rail Games" => "Honkai: Star Rail",
        _ => title.Replace('_', ' ')
    };

    private static string? XboxTarget(string dir)
    {
        string config = Read(Path.Combine(dir, "MicrosoftGame.config"));
        if (config.Length == 0) return null;
        try
        {
            return XDocument.Parse(config).Descendants().Where(e => e.Name.LocalName == "Executable")
                .Select(e => RelativeTarget(dir, e.Attribute("Name")?.Value))
                .FirstOrDefault(p => p != null && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !IsHelperExecutable(Path.GetFileName(p)));
        }
        catch (XmlException) { return null; }
    }

    private static bool ContainsAny(string text, params string[] fragments) =>
        fragments.Any(f => text.Contains(f, StringComparison.OrdinalIgnoreCase));

    public static bool IsHelperExecutable(string fileName) => ContainsAny(fileName,
        "unins", "crashhandler", "crashreport", "crashpad", "upload_crash", "redist", "prereq", "setup", "install",
        "update", "helper", "anticheat", "battleye", "dxweb", "dotnet", "cefprocess", "eac_", "_eac", "_be.exe",
        "beservice", "launcher", "leagueclient", "riotclient", "bootstrap", "upgrader", "createdump", "editor.exe",
        "diagnostic", "patcher", "config.exe", "benchmark", "dedicatedserver", "supporttool", "webbrowser", "gamebrowser");

    private static bool IsShipping(string? path) => path?.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase) == true;

    private string? Pick(string folder, string title)
    {
        var pending = new Queue<(string Dir, int Depth)>();
        pending.Enqueue((folder, 0));
        var candidates = new List<(string Path, int Score, long Size)>();
        int budget = 96;
        while (budget-- > 0 && pending.TryDequeue(out var entry))
        {
            var (dir, depth) = entry;
            foreach (string file in Entries(dir, "*.exe", false, 64))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (IsHelperExecutable(Path.GetFileName(file))) continue;
                int score = -depth;
                if (IsShipping(file)) score += 100;
                if (name.Equals(title, StringComparison.OrdinalIgnoreCase)) score += 50;
                if (title.Split(' ').Any(w => w.Length >= 4 && name.Contains(w, StringComparison.OrdinalIgnoreCase))) score += 20;
                if (ContainsAny(dir, @"\Win64", @"\x64", @"\Ship")) score += 5;
                if (dir.EndsWith(@"\x64", StringComparison.OrdinalIgnoreCase)) score += 1;
                try { candidates.Add((file, score, new FileInfo(file).Length)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (depth >= 5 || pending.Count >= budget) continue;
            foreach (string child in Entries(dir, "*", true, 96))
            {
                string name = Path.GetFileName(child);
                if (name.StartsWith('.') || name.StartsWith('_') || name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase) ||
                    ContainsAny(name, "Redist", "Engine", "Support", "ThirdParty", "Plugins", "AntiCheat", "Prereq", "Crash", "Tools", "Installer", "BeyondAssets")) continue;
                pending.Enqueue((child, depth + 1));
            }
        }
        return candidates.OrderByDescending(c => c.Score).ThenByDescending(c => c.Size)
            .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase).Select(c => c.Path).FirstOrDefault();
    }

    public static string AcfField(string content, string key)
    {
        var match = Regex.Match(content, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "";
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPathRegex();
}
