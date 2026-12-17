using System.Runtime.InteropServices;

namespace Nexus.App.Services;

public readonly record struct ScreenMode(uint Width, uint Height, uint Hz, bool Interlaced)
{
    public bool IsValid => Width > 0 && Height > 0;
    public override string ToString() =>
        $"{Width} × {Height}  ·  {(Hz > 1 ? $"{Hz} Hz" : "Default refresh")}{(Interlaced ? " interlaced" : "")}";
}

public record DisplayInfo(string Name, string Connection, string Current, string Modes,
    string DeviceName = "", ScreenMode? CurrentMode = null, ScreenMode[]? ModeList = null,
    int? Brightness = null, string? BrightnessKind = null)
{
    public bool HasBrightness => Brightness.HasValue && !string.IsNullOrEmpty(BrightnessKind);
    public double BrightnessValue => Brightness ?? 0;
    public string BrightnessLabel => HasBrightness ? $"Brightness {Brightness}%  ·  {BrightnessKind}" : "Brightness control unavailable";
    public ScreenMode[] SwitchableModes => (ModeList ?? []).Where(m => CurrentMode is null || m != CurrentMode.Value).ToArray();
    public bool CanSwitchMode => !string.IsNullOrEmpty(DeviceName) && SwitchableModes.Length > 0;
}

internal static class DisplayProvider
{
    private const uint DmDisplayFlags = 0x00200000;
    private const uint DmPelsWidth = 0x00080000;
    private const uint DmPelsHeight = 0x00100000;
    private const uint DmDisplayFrequency = 0x00400000;
    private const uint CdsUpdateRegistry = 0x00000001;
    private const uint CdsTest = 0x00000002;

    // Windows SDK wingdi.h DEVMODEW, including the fixed driver and form names.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(72)] public uint Fields;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(180)] public uint Flags;
        [FieldOffset(184)] public uint Hz;

        public readonly ScreenMode Read() => new(Width, Height, Hz, (Flags & 2) != 0);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? name, uint index, ref DisplayDevice device, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string name, int index, ref DevMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string deviceName, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr lparam);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx info);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr handle, out uint min, out uint current, out uint max);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr handle, uint value);

    private static IEnumerable<DisplayDevice> ActiveDevices(string? parent)
    {
        for (uint i = 0; i < 128; i++)
        {
            var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(parent, i, ref device, 0)) yield break;
            if ((device.Flags & 1) != 0) yield return device;
        }
    }

    public static DisplayInfo[] Read(CancellationToken token)
    {
        var screens = new List<DisplayInfo>();
        int? wmiBrightness = ReadWmiBrightness();
        var ddc = ReadDdcBrightnessMap();
        bool wmiAssigned = false;

        foreach (var adapter in ActiveDevices(null))
        {
            token.ThrowIfCancellationRequested();
            var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
            ScreenMode? currentMode = EnumDisplaySettings(adapter.Name, -1, ref mode) && mode.Read().IsValid
                ? mode.Read() : null;
            var current = currentMode?.ToString() ?? "Current mode unavailable";
            var modes = new HashSet<ScreenMode>();
            for (int i = 0; i < 4096 && EnumDisplaySettings(adapter.Name, i, ref mode); i++)
            {
                token.ThrowIfCancellationRequested();
                if (mode.Read().IsValid) modes.Add(mode.Read());
            }
            var orderedModes = modes.OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ThenByDescending(m => m.Hz).ToArray();
            var text = orderedModes.Length == 0 ? "No modes reported by the driver." : string.Join("\n", orderedModes);
            var primary = (adapter.Flags & 4) != 0 ? "  ·  Primary" : "";
            int? brightness = null;
            string? brightnessKind = null;
            if (ddc.TryGetValue(adapter.Name, out int ddcLevel))
            {
                brightness = ddcLevel;
                brightnessKind = "DDC/CI";
            }
            else if (wmiBrightness.HasValue && !wmiAssigned)
            {
                brightness = wmiBrightness.Value;
                brightnessKind = "WMI internal";
                wmiAssigned = true;
            }
            foreach (var monitor in ActiveDevices(adapter.Name).DefaultIfEmpty())
            {
                var name = string.IsNullOrWhiteSpace(monitor.Description) ? "Display" : monitor.Description;
                var source = (monitor.Name ?? adapter.Name).Replace(@"\\.\", "");
                screens.Add(new(name, $"{source}{primary}  ·  {adapter.Description}", current, text,
                    adapter.Name, currentMode, orderedModes, brightness, brightnessKind));
            }
        }
        return screens.ToArray();
    }

    public static int? ReadWmiBrightness()
    {
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!;
            dynamic locator = Activator.CreateInstance(type)!;
            dynamic wmi = locator.ConnectServer(".", @"root\WMI");
            dynamic items = wmi.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness");
            if ((int)items.Count < 1) return null;
            int value = Convert.ToInt32(items.ItemIndex(0).Properties_.Item("CurrentBrightness").Value);
            return value is >= 0 and <= 100 ? value : null;
        }
        catch { return null; }
    }

    public static bool SetBrightness(string deviceName, string kind, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        bool ok = kind == "WMI internal" ? SetWmiBrightness(percent) : SetDdcBrightness(deviceName, percent);
        if (ok) AppLog.Current.Write("Display", $"Set {deviceName} ({kind}) brightness to {percent}%");
        return ok;
    }

    private static bool SetWmiBrightness(int percent)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!;
            dynamic locator = Activator.CreateInstance(type)!;
            dynamic wmi = locator.ConnectServer(".", @"root\WMI");
            dynamic items = wmi.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods");
            if ((int)items.Count < 1) return false;
            items.ItemIndex(0).WmiSetBrightness(1, (byte)percent);
            return true;
        }
        catch { return false; }
    }

    private static Dictionary<string, int> ReadDdcBrightnessMap()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
            {
                var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
                if (!GetMonitorInfo(hMon, ref info) || string.IsNullOrEmpty(info.Device)) return true;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0 || count > 8) return true;
                var monitors = new PhysicalMonitor[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors)) return true;
                try
                {
                    if (GetMonitorBrightness(monitors[0].Handle, out uint min, out uint cur, out uint max) && max > min)
                        map[info.Device] = (int)Math.Round((cur - min) * 100.0 / (max - min));
                }
                finally { DestroyPhysicalMonitors(count, monitors); }
                return true;
            }, IntPtr.Zero);
        }
        catch { /* DDC/CI optional */ }
        return map;
    }

    private static bool SetDdcBrightness(string deviceName, int percent)
    {
        bool applied = false;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
            {
                var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
                if (!GetMonitorInfo(hMon, ref info) || !string.Equals(info.Device, deviceName, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0 || count > 8) return false;
                var monitors = new PhysicalMonitor[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors)) return false;
                try
                {
                    if (GetMonitorBrightness(monitors[0].Handle, out uint min, out _, out uint max) && max > min)
                    {
                        uint raw = min + (uint)Math.Round((max - min) * (percent / 100.0));
                        applied = SetMonitorBrightness(monitors[0].Handle, raw);
                    }
                }
                finally { DestroyPhysicalMonitors(count, monitors); }
                return false;
            }, IntPtr.Zero);
        }
        catch { return false; }
        return applied;
    }

    public static (bool Ok, ScreenMode? Previous, string Message) ApplyModeTemporary(string deviceName, ScreenMode target)
    {
        if (string.IsNullOrWhiteSpace(deviceName) || !target.IsValid)
            return (false, null, "Invalid display mode.");
        var prev = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(deviceName, -1, ref prev) || !prev.Read().IsValid)
            return (false, null, "Current display mode unavailable.");
        var next = prev;
        next.Fields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmDisplayFlags;
        next.Width = target.Width;
        next.Height = target.Height;
        next.Hz = target.Hz;
        next.Flags = target.Interlaced ? (prev.Flags | 2u) : (prev.Flags & ~2u);
        if (ChangeDisplaySettingsEx(deviceName, ref next, IntPtr.Zero, CdsTest, IntPtr.Zero) != 0)
            return (false, null, $"Windows rejected {target} during safety pre-check.");
        if (ChangeDisplaySettingsEx(deviceName, ref next, IntPtr.Zero, 0, IntPtr.Zero) != 0)
            return (false, null, $"Could not apply {target}.");
        AppLog.Current.Write("Display", $"Temporarily applied {target} on {deviceName}");
        return (true, prev.Read(), $"Applied {target} temporarily.");
    }

    public static bool CommitMode(string deviceName, ScreenMode target)
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(deviceName, -1, ref mode)) return false;
        mode.Fields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmDisplayFlags;
        mode.Width = target.Width;
        mode.Height = target.Height;
        mode.Hz = target.Hz;
        mode.Flags = target.Interlaced ? (mode.Flags | 2u) : (mode.Flags & ~2u);
        bool ok = ChangeDisplaySettingsEx(deviceName, ref mode, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero) == 0;
        if (ok) AppLog.Current.Write("Display", $"Saved display mode {target} on {deviceName}");
        return ok;
    }

    public static bool RevertMode(string deviceName, ScreenMode previous)
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(deviceName, -1, ref mode)) return false;
        mode.Fields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmDisplayFlags;
        mode.Width = previous.Width;
        mode.Height = previous.Height;
        mode.Hz = previous.Hz;
        mode.Flags = previous.Interlaced ? (mode.Flags | 2u) : (mode.Flags & ~2u);
        bool ok = ChangeDisplaySettingsEx(deviceName, ref mode, IntPtr.Zero, 0, IntPtr.Zero) == 0;
        if (ok) AppLog.Current.Write("Display", $"Reverted display mode to {previous} on {deviceName}");
        return ok;
    }
}
