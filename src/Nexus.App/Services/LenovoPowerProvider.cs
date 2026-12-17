namespace Nexus.App.Services;

public sealed record LenovoThermalMode(int Code, string Name)
{
    public override string ToString() => Name;
}

public sealed record LenovoPowerInfo(bool Supported, bool CanControlThermal, int? ModeCode, string ModeName,
    int? CpuTempC, int? GpuTempC, string Summary)
{
    public static LenovoPowerInfo Unsupported { get; } = new(false, false, null, "", null, null, "");
}

public static class LenovoPowerProvider
{
    public static readonly LenovoThermalMode[] SafeModes =
    [
        new(1, "Quiet"),
        new(2, "Balance"),
        new(3, "Performance")
    ];

    public static string ThermalModeName(int code) => code switch
    {
        1 => "Quiet",
        2 => "Balance",
        3 => "Performance",
        255 => "Custom",
        _ => $"Mode {code}"
    };

    public static bool IsSafeThermalMode(int code) => code is 1 or 2 or 3;

    public static LenovoPowerInfo Read()
    {
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!;
            dynamic locator = Activator.CreateInstance(type)!;
            dynamic wmi = locator.ConnectServer(".", @"root\WMI");
            dynamic items = wmi.ExecQuery("SELECT * FROM LENOVO_GAMEZONE_DATA");
            if ((int)items.Count < 1) return LenovoPowerInfo.Unsupported;
            dynamic gz = items.ItemIndex(0);

            int? support = InvokeInt(gz, "IsSupportSmartFan");
            int? mode = InvokeInt(gz, "GetSmartFanMode");
            int? cpu = ValidTemp(InvokeInt(gz, "GetCPUTemp"));
            int? gpu = ValidTemp(InvokeInt(gz, "GetGPUTemp"));
            bool canControl = (support ?? 0) > 0;
            string modeName = mode.HasValue ? ThermalModeName(mode.Value) : "Unavailable";

            var parts = new List<string> { $"Thermal mode: {modeName}" };
            if (cpu.HasValue) parts.Add($"CPU {cpu} °C");
            if (gpu.HasValue) parts.Add($"GPU {gpu} °C");
            return new LenovoPowerInfo(true, canControl, mode, modeName, cpu, gpu, string.Join("  ·  ", parts));
        }
        catch { return LenovoPowerInfo.Unsupported; }
    }

    public static (bool Ok, string Message) SetThermalMode(int mode)
    {
        if (!IsSafeThermalMode(mode)) return (false, "Unsupported Lenovo thermal mode.");
        if (!ElevationService.IsElevated())
            return (false, "Administrator privileges are required to change Lenovo thermal mode. Use Settings → Restart as administrator.");
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!;
            dynamic locator = Activator.CreateInstance(type)!;
            dynamic wmi = locator.ConnectServer(".", @"root\WMI");
            dynamic items = wmi.ExecQuery("SELECT * FROM LENOVO_GAMEZONE_DATA");
            if ((int)items.Count < 1) return (false, "Lenovo thermal interface not found.");
            dynamic gz = items.ItemIndex(0);
            dynamic inParams = gz.Methods_.Item("SetSmartFanMode").InParameters.SpawnInstance_();
            inParams.Properties_.Item("Data").Value = mode;
            gz.ExecMethod_("SetSmartFanMode", inParams);
            int? verified = InvokeInt(gz, "GetSmartFanMode");
            string name = ThermalModeName(mode);
            if (verified == mode)
            {
                string msg = $"Switched Lenovo thermal mode to {name}.";
                AppLog.Current.Write("Power", msg);
                return (true, msg);
            }
            return (false, $"Lenovo firmware reported {ThermalModeName(verified ?? -1)} after requesting {name}.");
        }
        catch (Exception)
        {
            return (false, "Could not change Lenovo thermal mode. Check administrator privileges.");
        }
    }

    private static int? ValidTemp(int? value) => value is > 0 and <= 125 ? value : null;

    private static int? InvokeInt(dynamic instance, string method)
    {
        try
        {
            dynamic outParams = instance.ExecMethod_(method);
            object? data = outParams?.Properties_.Item("Data")?.Value;
            return data is null or DBNull ? null : Convert.ToInt32(data);
        }
        catch { return null; }
    }
}
