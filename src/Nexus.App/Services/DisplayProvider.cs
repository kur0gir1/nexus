using System.Runtime.InteropServices;

namespace Nexus.App.Services;

public readonly record struct ScreenMode(uint Width, uint Height, uint Hz, bool Interlaced)
{
    public bool IsValid => Width > 0 && Height > 0;
    public override string ToString() =>
        $"{Width} × {Height}  ·  {(Hz > 1 ? $"{Hz} Hz" : "Default refresh")}{(Interlaced ? " interlaced" : "")}";
}

public record DisplayInfo(string Name, string Connection, string Current, string Modes);

internal static class DisplayProvider
{
    // Windows SDK wingdi.h DEVMODEW, including the fixed driver and form names.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? name, uint index, ref DisplayDevice device, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string name, int index, ref DevMode mode);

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
        foreach (var adapter in ActiveDevices(null))
        {
            token.ThrowIfCancellationRequested();
            var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
            var current = EnumDisplaySettings(adapter.Name, -1, ref mode) && mode.Read().IsValid
                ? mode.Read().ToString() : "Current mode unavailable";
            var modes = new HashSet<ScreenMode>();
            for (int i = 0; i < 4096 && EnumDisplaySettings(adapter.Name, i, ref mode); i++)
            {
                token.ThrowIfCancellationRequested();
                if (mode.Read().IsValid) modes.Add(mode.Read());
            }
            var text = modes.Count == 0 ? "No modes reported by the driver." : string.Join("\n",
                modes.OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ThenByDescending(m => m.Hz));
            var primary = (adapter.Flags & 4) != 0 ? "  ·  Primary" : "";
            foreach (var monitor in ActiveDevices(adapter.Name).DefaultIfEmpty())
            {
                var name = string.IsNullOrWhiteSpace(monitor.Description) ? "Display" : monitor.Description;
                var source = (monitor.Name ?? adapter.Name).Replace(@"\\.\", "");
                screens.Add(new(name, $"{source}{primary}  ·  {adapter.Description}", current, text));
            }
        }
        return screens.ToArray();
    }
}
