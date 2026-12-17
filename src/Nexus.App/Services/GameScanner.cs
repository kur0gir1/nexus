using Microsoft.Win32;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nexus.App.Services;

public sealed record DiscoveredGame(string Title, string Source, string ExecutablePath)
{
    public string Identity => TrackedGame.Key(ExecutablePath);
}

public static partial class GameScanner
{
    private static readonly string[] IgnoredExeSubstrings =
    [
        "unins", "crash", "redist", "prereq", "setup", "install", "updater", "helper",
        "anticheat", "battleye", "vcredist", "dxweb", "dotnet", "report", "cefprocess",
        "webhelper", "vc_redist", "eac_", "beservice"
    ];

    public static Task<DiscoveredGame[]> ScanAsync(CancellationToken token) => Task.Run(() =>
    {
        var found = new Dictionary<string, DiscoveredGame>(StringComparer.OrdinalIgnoreCase);
        void Add(string title, string source, string? exe)
        {
            if (found.Count >= 64 || string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(exe)) return;
            try
            {
                string full = Path.GetFullPath(exe);
                if (!File.Exists(full) || !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
                found.TryAdd(TrackedGame.Key(full), new(title.Trim(), source, full));
            }
            catch { }
        }

        ScanSteam(Add, token);
        ScanEpic(Add, token);
        ScanXbox(Add, token);
        ScanRiot(Add, token);
        return found.Values.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToArray();
    }, token);

    private static void ScanSteam(Action<string, string, string?> add, CancellationToken token)
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath && Directory.Exists(steamPath))
                libraries.Add(steamPath);
        }
        catch { }
        string defaultSteam = @"C:\Program Files (x86)\Steam";
        if (Directory.Exists(defaultSteam)) libraries.Add(defaultSteam);

        foreach (var root in libraries.ToArray())
        {
            string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                foreach (Match m in VdfPathRegex().Matches(File.ReadAllText(vdf)))
                {
                    string dir = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(dir)) libraries.Add(dir);
                }
            }
            catch { }
        }

        foreach (var lib in libraries)
        {
            string steamApps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(steamApps)) continue;
            foreach (var acf in SafeEnumerateFiles(steamApps, "appmanifest_*.acf"))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    string text = File.ReadAllText(acf);
                    string name = AcfField(text, "name");
                    string installDir = AcfField(text, "installdir");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installDir)) continue;
                    if (name.Contains("Steamworks", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Proton", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)) continue;
                    string gameDir = Path.Combine(steamApps, "common", installDir);
                    if (Directory.Exists(gameDir))
                        add(name, "Steam", PickPrimaryExecutable(gameDir, name));
                }
                catch { }
            }
        }
    }

    private static void ScanEpic(Action<string, string, string?> add, CancellationToken token)
    {
        string manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifests)) return;
        foreach (var item in SafeEnumerateFiles(manifests, "*.item"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(item));
                var root = doc.RootElement;
                string? name = root.TryGetProperty("DisplayName", out var n) ? n.GetString() : null;
                string? loc = root.TryGetProperty("InstallLocation", out var l) ? l.GetString() : null;
                string? launch = root.TryGetProperty("LaunchExecutable", out var e) ? e.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(loc)) continue;
                string? exe = !string.IsNullOrWhiteSpace(launch) ? Path.Combine(loc, launch) : PickPrimaryExecutable(loc, name);
                add(name, "Epic Games", exe);
            }
            catch { }
        }
    }

    private static void ScanXbox(Action<string, string, string?> add, CancellationToken token)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                string xboxDir = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                if (!Directory.Exists(xboxDir)) continue;
                foreach (var dir in Directory.EnumerateDirectories(xboxDir))
                {
                    token.ThrowIfCancellationRequested();
                    string content = Path.Combine(dir, "Content");
                    string searchDir = Directory.Exists(content) ? content : dir;
                    string name = Path.GetFileName(dir);
                    string? exe = ParseXboxConfigExe(searchDir) ?? PickPrimaryExecutable(searchDir, name);
                    add(name, "Xbox", exe);
                }
            }
            catch { }
        }
    }

    private static void ScanRiot(Action<string, string, string?> add, CancellationToken token)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                string riot = Path.Combine(drive.RootDirectory.FullName, "Riot Games");
                if (!Directory.Exists(riot)) continue;
                foreach (var dir in Directory.EnumerateDirectories(riot))
                {
                    string name = Path.GetFileName(dir);
                    if (name.Equals("Riot Client", StringComparison.OrdinalIgnoreCase)) continue;
                    add(name, "Riot Games", PickPrimaryExecutable(dir, name));
                }
            }
            catch { }
        }
    }

    private static string? ParseXboxConfigExe(string dir)
    {
        string cfg = Path.Combine(dir, "MicrosoftGame.config");
        if (!File.Exists(cfg)) return null;
        try
        {
            var match = XboxExeRegex().Match(File.ReadAllText(cfg));
            if (match.Success)
            {
                string path = Path.Combine(dir, match.Groups[1].Value);
                if (File.Exists(path)) return path;
            }
        }
        catch { }
        return null;
    }

    public static bool IsHelperExecutable(string fileName) =>
        IgnoredExeSubstrings.Any(bad => fileName.Contains(bad, StringComparison.OrdinalIgnoreCase));

    public static string? PickPrimaryExecutable(string folder, string title)
    {
        var candidates = new List<(string Path, long Size, bool NameMatch, int Depth)>();
        void Visit(string current, int depth)
        {
            if (depth > 3) return;
            foreach (var file in SafeEnumerateFiles(current, "*.exe"))
            {
                string name = Path.GetFileName(file);
                if (IsHelperExecutable(name)) continue;
                try
                {
                    var info = new FileInfo(file);
                    bool match = title.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Any(w => w.Length >= 4 && name.Contains(w, StringComparison.OrdinalIgnoreCase));
                    candidates.Add((file, info.Length, match, depth));
                }
                catch { }
            }
            if (depth < 3)
            {
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(current))
                    {
                        string subName = Path.GetFileName(sub);
                        if (subName.StartsWith('_') || subName.Equals("Redist", StringComparison.OrdinalIgnoreCase)) continue;
                        Visit(sub, depth + 1);
                    }
                }
                catch { }
            }
        }
        Visit(folder, 0);
        return candidates
            .OrderByDescending(c => c.NameMatch)
            .ThenBy(c => c.Depth)
            .ThenByDescending(c => c.Size)
            .Select(c => c.Path)
            .FirstOrDefault();
    }

    public static string AcfField(string content, string key)
    {
        var match = Regex.Match(content, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "";
    }

    private static IEnumerable<string> SafeEnumerateFiles(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern); }
        catch { return []; }
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex VdfPathRegex();

    [GeneratedRegex("Name=\"([^\"]+\\.exe)\"", RegexOptions.IgnoreCase)]
    private static partial Regex XboxExeRegex();
}
