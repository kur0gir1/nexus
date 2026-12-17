using Nexus.App.Services;

namespace Nexus.App.Tests;

public static class ControlChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    public static Task RunAsync()
    {
        Check(!new ScreenMode(0, 1080, 60, false).IsValid, "Invalid desktop mode");
        Check(new ScreenMode(1920, 1080, 1, false).ToString().Contains("Default refresh"), "Driver default");
        Check(new ScreenMode(1920, 1080, 144, true).ToString().Contains("144 Hz interlaced"), "Refresh units");
        Check(BatteryInfo.FormatCapacity(0, true).StartsWith("0 "), "Empty battery");
        Check(BatteryInfo.FormatCapacity(0) == "Unavailable", "Missing design capacity");
        Check(BatteryInfo.FormatCapacity(null) == "Unavailable", "Missing charge");
        return Task.CompletedTask;
    }
}
