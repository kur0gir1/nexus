using System.Globalization;
using System.Text;
using Nexus.App.ViewModels;

namespace Nexus.App.Services;

public sealed record PeacePresetItem(string Name, string FilePath)
{
    public override string ToString() => Name;
}

public static class AudioEnhancementService
{
    public const string DefaultConfigDir = @"C:\Program Files\EqualizerAPO\config";
    private const string NexusIncludeFile = "nexus.txt";
    private const string NexusIncludeLine = "Include: nexus.txt";

    private static string BackupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nexus", "eqapo-config.backup.txt");

    public static bool IsEngineInstalled(string configDir = DefaultConfigDir) =>
        Directory.Exists(configDir) && File.Exists(Path.Combine(configDir, "config.txt"));

    public static bool IsNexusActive(string configDir = DefaultConfigDir)
    {
        try
        {
            string cfg = Path.Combine(configDir, "config.txt");
            return File.Exists(cfg) && File.ReadAllText(cfg).Contains(NexusIncludeLine, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static EqPreset[] BuiltInPresets { get; } =
    [
        new("Flat (Reference)", 0, [new EqBand { Filter = 0, Frequency = 1000, Gain = 0, Q = 1 }]),
        new("Gaming — Footsteps & Clarity", -2, [
            new EqBand { Filter = 1, Frequency = 80, Gain = -1.5, Q = 0.7 },
            new EqBand { Filter = 0, Frequency = 250, Gain = -2.0, Q = 1.0 },
            new EqBand { Filter = 0, Frequency = 2000, Gain = 3.0, Q = 1.2 },
            new EqBand { Filter = 0, Frequency = 4000, Gain = 4.0, Q = 1.4 },
            new EqBand { Filter = 2, Frequency = 8000, Gain = 2.5, Q = 0.7 }
        ]),
        new("FxSound — Bass Boost", -5, [
            new EqBand { Filter = 1, Frequency = 65, Gain = 6.0, Q = 0.7 },
            new EqBand { Filter = 0, Frequency = 125, Gain = 3.5, Q = 1.1 },
            new EqBand { Filter = 0, Frequency = 350, Gain = -1.5, Q = 1.0 },
            new EqBand { Filter = 2, Frequency = 10000, Gain = 2.0, Q = 0.7 }
        ]),
        new("FxSound — Vocal & Clarity", -3, [
            new EqBand { Filter = 1, Frequency = 100, Gain = -2.0, Q = 0.7 },
            new EqBand { Filter = 0, Frequency = 1500, Gain = 2.5, Q = 1.2 },
            new EqBand { Filter = 0, Frequency = 3500, Gain = 3.5, Q = 1.3 },
            new EqBand { Filter = 2, Frequency = 9000, Gain = 2.0, Q = 0.7 }
        ]),
        new("Music — Harman Warm", -3.5, [
            new EqBand { Filter = 1, Frequency = 95, Gain = 4.0, Q = 0.7 },
            new EqBand { Filter = 0, Frequency = 250, Gain = -1.0, Q = 1.0 },
            new EqBand { Filter = 0, Frequency = 3000, Gain = 2.0, Q = 1.2 },
            new EqBand { Filter = 2, Frequency = 11000, Gain = 2.5, Q = 0.7 }
        ]),
        new("Cinema — Wide Dynamic", -4, [
            new EqBand { Filter = 1, Frequency = 70, Gain = 5.0, Q = 0.7 },
            new EqBand { Filter = 0, Frequency = 500, Gain = -1.5, Q = 1.0 },
            new EqBand { Filter = 0, Frequency = 2800, Gain = 2.5, Q = 1.2 },
            new EqBand { Filter = 2, Frequency = 12000, Gain = 3.5, Q = 0.7 }
        ])
    ];

    public static double EffectivePreamp(EqPreset preset, bool antiClipping)
    {
        double maxGain = preset.Bands.Where(b => b.Gain > 0).Select(b => b.Gain).DefaultIfEmpty(0).Max();
        double preamp = preset.Preamp;
        if (antiClipping && preamp + maxGain > 0)
            preamp = Math.Clamp(-maxGain, -24, 0);
        return Math.Clamp(preamp, -24, 24);
    }

    public static string FormatApoConfig(string? endpointName, EqPreset preset, bool allDevices, bool antiClipping, bool bypass)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Managed by NEXUS Windows Audio Enhancement");
        sb.AppendLine($"# Preset: {preset.Name}");
        if (bypass)
        {
            sb.AppendLine("# Status: Bypassed (0 dB transparent pass-through)");
            return sb.ToString();
        }
        sb.AppendLine(allDevices || string.IsNullOrWhiteSpace(endpointName)
            ? "Device: all"
            : $"Device: {endpointName.Replace('\r', ' ').Replace('\n', ' ').Trim()}");
        double preamp = EffectivePreamp(preset, antiClipping);
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Preamp: {preamp:0.##} dB"));
        foreach (var band in preset.Bands)
        {
            if (!band.IsValid() || Math.Abs(band.Gain) < 0.01) continue;
            string type = band.Filter switch { 1 => "LSC", 2 => "HSC", _ => "PK" };
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"Filter: ON {type} Fc {band.Frequency:0.##} Hz Gain {band.Gain:0.##} dB Q {band.Q:0.##}"));
        }
        return sb.ToString();
    }

    public static (bool Ok, string Message) ApplyLive(string? endpointName, EqPreset preset, bool allDevices,
        bool antiClipping, bool bypass, string configDir = DefaultConfigDir)
    {
        if (!preset.IsValid()) return (false, "Enter a valid preset name, preamp, and 1–12 bands before applying.");
        if (!IsEngineInstalled(configDir))
            return (false, "Equalizer APO engine not detected. Install Equalizer APO to enable real-time Windows Audio Enhancement.");

        try
        {
            string mainCfg = Path.Combine(configDir, "config.txt");
            string nexusCfg = Path.Combine(configDir, NexusIncludeFile);

            // Preserve original config.txt (e.g., Peace GUI) once so Restore always works.
            if (!File.Exists(BackupPath) && File.Exists(mainCfg))
            {
                string original = File.ReadAllText(mainCfg);
                if (!original.Contains(NexusIncludeLine, StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)!);
                    File.WriteAllText(BackupPath, original, Encoding.UTF8);
                }
            }

            string content = FormatApoConfig(endpointName, preset, allDevices, antiClipping, bypass);
            File.WriteAllText(nexusCfg, content, Encoding.UTF8);
            File.WriteAllText(mainCfg, NexusIncludeLine + Environment.NewLine, Encoding.UTF8);

            string target = allDevices || string.IsNullOrWhiteSpace(endpointName) ? "all audio devices" : endpointName;
            string msg = bypass
                ? "Windows Audio Enhancement bypassed (0 dB pass-through)."
                : $"Applied \"{preset.Name}\" live to {target} via Windows Audio Enhancement (Equalizer APO).";
            AppLog.Current.Write("Audio", msg);
            return (true, msg);
        }
        catch (UnauthorizedAccessException)
        {
            return (false, "Windows denied writing to Equalizer APO config. Use Settings → Restart as administrator.");
        }
        catch (Exception)
        {
            return (false, "Could not update Windows Audio Enhancement configuration.");
        }
    }

    public static (bool Ok, string Message) RestoreOriginalConfig(string configDir = DefaultConfigDir)
    {
        try
        {
            string mainCfg = Path.Combine(configDir, "config.txt");
            if (File.Exists(BackupPath))
                File.WriteAllText(mainCfg, File.ReadAllText(BackupPath, Encoding.UTF8), Encoding.UTF8);
            else if (File.Exists(mainCfg))
                File.WriteAllText(mainCfg, "# Restored by NEXUS" + Environment.NewLine, Encoding.UTF8);
            AppLog.Current.Write("Audio", "Restored original Equalizer APO config.txt");
            return (true, "Restored original Windows Audio Enhancement config.");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, "Administrator privileges needed to restore Equalizer APO config.");
        }
        catch (Exception)
        {
            return (false, "Could not restore Equalizer APO config.");
        }
    }

    public static PeacePresetItem[] ListPeacePresets(string configDir = DefaultConfigDir)
    {
        if (!Directory.Exists(configDir)) return [];
        try
        {
            return Directory.EnumerateFiles(configDir, "*.peace")
                .Select(f => new PeacePresetItem(Path.GetFileNameWithoutExtension(f), f))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch { return []; }
    }

    public static EqPreset? ParsePeacePreset(string name, string content)
    {
        var freqs = new Dictionary<int, double>();
        var gains = new Dictionary<int, double>();
        var qs = new Dictionary<int, double>();
        double preamp = 0;
        string section = "";

        foreach (var raw in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line[..eq].Trim();
            string v = line[(eq + 1)..].Trim();
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double num)) continue;

            if (section.Equals("General", StringComparison.OrdinalIgnoreCase) && k.Equals("PreAmp", StringComparison.OrdinalIgnoreCase))
                preamp = Math.Clamp(num, -24, 24);
            else if (section.Equals("Frequencies", StringComparison.OrdinalIgnoreCase) && k.StartsWith("Frequency", StringComparison.OrdinalIgnoreCase) && int.TryParse(k[9..], out int fi))
                freqs[fi] = num;
            else if (section.Equals("Gains", StringComparison.OrdinalIgnoreCase) && k.StartsWith("Gain", StringComparison.OrdinalIgnoreCase) && int.TryParse(k[4..], out int gi))
                gains[gi] = num;
            else if (section.Equals("Qualities", StringComparison.OrdinalIgnoreCase) && k.StartsWith("Quality", StringComparison.OrdinalIgnoreCase) && int.TryParse(k[7..], out int qi))
                qs[qi] = num;
        }

        var bands = new List<EqBand>();
        foreach (int idx in freqs.Keys.OrderBy(x => x))
        {
            if (bands.Count >= 12) break;
            double f = freqs[idx];
            double g = gains.GetValueOrDefault(idx, 0);
            double q = qs.GetValueOrDefault(idx, 1.0);
            if (f < 20 || f > 20000) continue;
            bands.Add(new EqBand { Filter = 0, Frequency = f, Gain = Math.Clamp(g, -24, 24), Q = Math.Clamp(q, 0.1, 20) });
        }
        if (bands.Count == 0) return null;
        string cleanName = string.IsNullOrWhiteSpace(name) ? "Imported Peace preset" : name.Trim();
        if (cleanName.Length > 48) cleanName = cleanName[..48];
        return new EqPreset(cleanName, preamp, bands.ToArray());
    }
}
