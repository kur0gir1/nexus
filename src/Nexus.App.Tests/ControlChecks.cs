using Nexus.App.Services;
using Nexus.App.ViewModels;

namespace Nexus.App.Tests;

public static class ControlChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    public static async Task RunAsync()
    {
        Check(!new ScreenMode(0, 1080, 60, false).IsValid, "Invalid desktop mode");
        Check(new ScreenMode(1920, 1080, 1, false).ToString().Contains("Default refresh"), "Driver default");
        Check(new ScreenMode(1920, 1080, 144, true).ToString().Contains("144 Hz interlaced"), "Refresh units");
        Check(BatteryInfo.FormatCapacity(0, true).StartsWith("0 "), "Empty battery");
        Check(BatteryInfo.FormatCapacity(0) == "Unavailable", "Missing design capacity");
        Check(BatteryInfo.FormatCapacity(null) == "Unavailable", "Missing charge");
        var output = new AudioEndpoint("test", "Speakers", false, true, 0, false);
        Check(output.HasControls && output.Label.Contains("Default"), "Default output at zero volume");
        Check(!(output with { Volume = null }).HasControls, "No endpoint controls");
        Check(output.PresetKey != (output with { Id = "other" }).PresetKey, "Endpoint identity");
        var preset = new EqPreset("Test", -2.5, [new EqBand()]);
        Check(preset.IsValid(), "Valid preset");
        Check(!(preset with { Preamp = double.NaN }).IsValid(), "Reject undefined gain");
        Check(!(preset with { Bands = [new EqBand { Q = 0 }] }).IsValid(), "Reject invalid Q");
        Check(!(preset with { Bands = [new EqBand { Frequency = 30000 }] }).IsValid(), "Reject invalid frequency");
        var editor = new PresetViewModel();
        editor.Edit(preset);
        editor.Bands[0].Gain = -1;
        Check(preset.Bands[0].Gain == 0, "Draft edit must leave original intact");
        // A test host must never be eligible for NEXUS startup registration.
        if (!string.Equals(Path.GetFileName(Environment.ProcessPath), "Nexus.App.exe", StringComparison.OrdinalIgnoreCase))
        {
            bool blocked = false;
            try { await StartupService.IsEnabledAsync(); }
            catch (InvalidOperationException) { blocked = true; }
            Check(blocked, "Unexpected startup host must be refused");
        }

        Check(!ProcessControl.CanTerminate(4, "System").Allowed, "Protect System PID");
        Check(!ProcessControl.CanTerminate(Environment.ProcessId, "Nexus.App.exe").Allowed, "Protect self PID");
        Check(!ProcessControl.CanTerminate(1234, "lsass.exe").Allowed, "Protect lsass");
        Check(ProcessControl.CanTerminate(99999, "notepad.exe").Allowed, "Allow normal user process");

        Check(LenovoPowerProvider.IsSafeThermalMode(1) && LenovoPowerProvider.IsSafeThermalMode(2) && LenovoPowerProvider.IsSafeThermalMode(3), "Safe Lenovo modes");
        Check(!LenovoPowerProvider.IsSafeThermalMode(255) && LenovoPowerProvider.ThermalModeName(255) == "Custom", "Reject unsafe thermal mode write");
        var lenovo = LenovoPowerProvider.Read();
        if (lenovo.Supported) Console.WriteLine($"Lenovo WMI: {lenovo.Summary}");

        Check(Diagnostics.IsPrivateIpv4(System.Net.IPAddress.Parse("192.168.1.5")) && !Diagnostics.IsPrivateIpv4(System.Net.IPAddress.Parse("8.8.8.8")), "Private IPv4 check");

        var logDir = Directory.CreateTempSubdirectory("nexus-log-");
        try
        {
            var logPath = Path.Combine(logDir.FullName, "test.log");
            var log = new AppLog(logPath);
            log.Write("Test", "First entry\nsecond line");
            var (text, count, bytes) = await log.ReadRecentAsync(10);
            Check(count == 1 && bytes > 0 && text.Contains("First entry second line"), "Log persistence");
            await log.ClearAsync();
            var (_, afterClear, _) = await log.ReadRecentAsync(10);
            Check(afterClear == 0 && !File.Exists(logPath), "Log clear");
        }
        finally { logDir.Delete(true); }
    }
}
