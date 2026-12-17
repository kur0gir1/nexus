using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Nexus.App.Models;

namespace Nexus.App.Services;

public sealed class UsbHidProvider
{
    private const ushort RongYuanVendor = 0x3151;
    private const ushort YinchenVendor = 0x38EE;
    private const uint DigcfPresent = 0x02;
    private const uint DigcfDeviceInterface = 0x10;
    private const uint GenericReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 0x03;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int HidpStatusSuccess = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes { public int Size; public ushort VendorId, ProductId, Version; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort LinkNodes, InBtn, InVal, InIdx, OutBtn, OutVal, OutIdx, FeatBtn, FeatVal, FeatIdx;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceData { public int Size; public Guid ClassGuid; public int Flags; public IntPtr Reserved; }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(IntPtr handle, ref HidAttributes attr);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(IntPtr handle, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetProductString(IntPtr handle, StringBuilder buffer, int bytes);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetSerialNumberString(IntPtr handle, StringBuilder buffer, int bytes);
    [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_SetFeature(IntPtr handle, byte[] report, int length);
    [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_GetFeature(IntPtr handle, byte[] report, int length);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string? enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, uint index, ref InterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int required, IntPtr info);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private sealed record Collection(ushort Vid, ushort Pid, string Name, string Serial, ushort Page, ushort Usage,
        ushort InputLength, ushort OutputLength, ushort FeatureLength, string Path);

    public Task<Peripheral[]> ReadAsync(CancellationToken token) => Task.Run(async () =>
    {
        var collections = Enumerate(token);
        var devices = new List<Peripheral>();
        foreach (var group in collections.GroupBy(c => DeviceKey(c.Vid, c.Pid, c.Serial)))
        {
            token.ThrowIfCancellationRequested();
            var items = group.ToArray();
            var sample = items[0];
            bool hasAdapter = items.Any(IsKnownBatteryInterface);
            if (!hasAdapter && !IsWirelessProduct(sample.Name)) continue;

            string name = string.IsNullOrWhiteSpace(sample.Name)
                ? $"USB Peripheral ({sample.Vid:X4}:{sample.Pid:X4})" : sample.Name;
            string kind = InferKind(name, items.Select(x => (x.Page, x.Usage)));
            string transport = IsWirelessProduct(name) || hasAdapter ? "2.4 GHz USB" : "USB HID";
            devices.Add(await ReadDeviceAsync(group.Key, name, kind, transport, items, token));
        }
        return devices.OrderByDescending(x => x.Connected).ThenBy(x => x.Name).ToArray();
    }, token);

    private static List<Collection> Enumerate(CancellationToken token)
    {
        var list = new List<Collection>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == new IntPtr(-1)) return list;
        try
        {
            for (uint i = 0; i < 1024; i++)
            {
                token.ThrowIfCancellationRequested();
                var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
                if (required <= 4) continue;
                var buffer = Marshal.AllocHGlobal(required);
                try
                {
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, out _, IntPtr.Zero)) continue;
                    string? path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var handle = CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                    if (handle == new IntPtr(-1)) continue;
                    try
                    {
                        var attr = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
                        if (!HidD_GetAttributes(handle, ref attr)) continue;
                        var prod = new StringBuilder(128);
                        var serial = new StringBuilder(128);
                        string name = HidD_GetProductString(handle, prod, prod.Capacity * 2) ? prod.ToString().Trim() : "";
                        string sn = HidD_GetSerialNumberString(handle, serial, serial.Capacity * 2) ? serial.ToString().Trim() : "";
                        ushort page = 0, usage = 0, inLen = 0, outLen = 0, featLen = 0;
                        if (HidD_GetPreparsedData(handle, out var ppd))
                        {
                            try
                            {
                                if (HidP_GetCaps(ppd, out var caps) == HidpStatusSuccess)
                                {
                                    page = caps.UsagePage;
                                    usage = caps.Usage;
                                    inLen = caps.InputLength;
                                    outLen = caps.OutputLength;
                                    featLen = caps.FeatureLength;
                                }
                            }
                            finally { HidD_FreePreparsedData(ppd); }
                        }
                        list.Add(new(attr.VendorId, attr.ProductId, name, sn, page, usage, inLen, outLen, featLen, path));
                    }
                    finally { CloseHandle(handle); }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    private static bool IsKnownBatteryInterface(Collection c) =>
        (c.Vid == RongYuanVendor && c.Page == 0xFFFF && c.Usage == 0x0002 && c.FeatureLength >= 65) ||
        (c.Vid == YinchenVendor && c.Page == 0xFF1C && c.Usage == 0x0092 && c.InputLength >= 64 && c.OutputLength >= 64);

    private static async Task<Peripheral> ReadDeviceAsync(string id, string name, string kind, string transport,
        Collection[] items, CancellationToken token)
    {
        var rongYuan = items.FirstOrDefault(c => c.Vid == RongYuanVendor && c.Page == 0xFFFF && c.Usage == 0x0002 && c.FeatureLength >= 65);
        if (rongYuan != null)
            return ReadRongYuan(id, name, kind, transport, rongYuan);

        var yinchen = items.FirstOrDefault(c => c.Vid == YinchenVendor && c.Page == 0xFF1C && c.Usage == 0x0092 && c.InputLength >= 64 && c.OutputLength >= 64);
        if (yinchen != null)
            return await ReadYinchenAsync(id, name, kind, transport, yinchen, token);

        return new Peripheral(id, name, kind, transport, true, BatteryState.Unsupported, []);
    }

    private static Peripheral ReadRongYuan(string id, string name, string kind, string transport, Collection target)
    {
        try
        {
            var handle = CreateFile(target.Path, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle == new IntPtr(-1))
                return new(id, name, kind, transport, true, ErrorForLastWin32(), []);
            try
            {
                // Read-only status poll (0xF7) with inverted-sum checksum byte (0x08) on 65-byte feature report.
                var req = new byte[target.FeatureLength];
                req[0] = 0x00;
                req[1] = 0xF7;
                req[8] = 0x08;
                if (!HidD_SetFeature(handle, req, req.Length))
                    return new(id, name, kind, transport, true, BatteryState.Error, []);
                Thread.Sleep(60);
                var rsp = new byte[target.FeatureLength];
                rsp[0] = 0x00;
                if (!HidD_GetFeature(handle, rsp, rsp.Length))
                    return new(id, name, kind, transport, true, BatteryState.Error, []);
                var (online, percent, charging) = ParseRongYuanBattery(rsp);
                if (online == false)
                    return new(id, name, kind, transport, false, BatteryState.Asleep, []);
                if (percent is int value)
                    return new(id, name, kind, transport, true, BatteryState.Available,
                        [new("Battery", value, DateTimeOffset.UtcNow, "2.4 GHz HID", charging)]);
                return new(id, name, kind, transport, true, BatteryState.Error, []);
            }
            finally { CloseHandle(handle); }
        }
        catch (Exception) { return new(id, name, kind, transport, true, BatteryState.Error, []); }
    }

    private static async Task<Peripheral> ReadYinchenAsync(string id, string name, string kind, string transport,
        Collection target, CancellationToken token)
    {
        try
        {
            var raw = CreateFile(target.Path, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);
            if (raw == new IntPtr(-1))
                return new(id, name, kind, transport, true, ErrorForLastWin32(), []);
            using var handle = new SafeFileHandle(raw, true);
            using var stream = new FileStream(handle, FileAccess.ReadWrite, target.InputLength, true);
            // Read-only status query (0x1A) on 64-byte vendor HID collection FF1C:0092.
            var req = new byte[target.OutputLength];
            req[0] = 0x04;
            req[3] = 0x1A;
            req[4] = 0x06;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(650));
            await stream.WriteAsync(req, timeout.Token);
            var rsp = new byte[target.InputLength];
            int read = await stream.ReadAsync(rsp, timeout.Token);
            if (read < 64)
                return new(id, name, kind, transport, false, BatteryState.Asleep, []);
            var (online, percent, charging) = ParseYinchenBattery(rsp);
            if (online == false)
                return new(id, name, kind, transport, false, BatteryState.Asleep, []);
            if (percent is int value)
                return new(id, name, kind, transport, true, BatteryState.Available,
                    [new("Battery", value, DateTimeOffset.UtcNow, "2.4 GHz HID", charging)]);
            return new(id, name, kind, transport, true, BatteryState.Error, []);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(id, name, kind, transport, false, BatteryState.Asleep, []); }
        catch (UnauthorizedAccessException) { return new(id, name, kind, transport, true, BatteryState.Denied, []); }
        catch (Exception) { return new(id, name, kind, transport, true, BatteryState.Error, []); }
    }

    private static BatteryState ErrorForLastWin32() =>
        Marshal.GetLastWin32Error() == 5 ? BatteryState.Denied : BatteryState.Error;

    public static string DeviceKey(ushort vid, ushort pid, string? serial) =>
        "hid-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{vid:X4}:{pid:X4}:{serial?.Trim() ?? ""}")));

    public static bool IsWirelessProduct(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Contains("2.4g", StringComparison.OrdinalIgnoreCase)
            || name.Contains("wireless", StringComparison.OrdinalIgnoreCase)
            || name.Contains("receiver", StringComparison.OrdinalIgnoreCase)
            || name.Contains("dongle", StringComparison.OrdinalIgnoreCase)
            || name.Contains("lightspeed", StringComparison.OrdinalIgnoreCase)
            || name.Contains("slipstream", StringComparison.OrdinalIgnoreCase)
            || name.Contains("hyperspeed", StringComparison.OrdinalIgnoreCase);
    }

    public static string InferKind(string? name, IEnumerable<(ushort Page, ushort Usage)> usages)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            if (name.Contains("mouse", StringComparison.OrdinalIgnoreCase)) return "Mouse";
            if (name.Contains("keyboard", StringComparison.OrdinalIgnoreCase)) return "Keyboard";
            if (name.Contains("headset", StringComparison.OrdinalIgnoreCase)
                || name.Contains("headphone", StringComparison.OrdinalIgnoreCase)
                || name.Contains("earbud", StringComparison.OrdinalIgnoreCase)) return "Headset";
        }
        bool mouse = false, keyboard = false;
        foreach (var (page, usage) in usages)
        {
            if (page == 0x0001 && usage == 0x0002) mouse = true;
            if (page == 0x0001 && usage == 0x0006) keyboard = true;
        }
        return mouse && !keyboard ? "Mouse" : keyboard && !mouse ? "Keyboard" : "Peripheral";
    }

    public static (bool? Online, int? Percent, bool Charging) ParseRongYuanBattery(ReadOnlySpan<byte> report)
    {
        if (report.Length < 65 || report[0] != 0x00) return (null, null, false);
        if (report[5] == 0) return (false, null, false);
        int level = report[2];
        bool charging = report[3] != 0;
        return BatteryLevel.Valid(level) ? (true, level, charging) : (null, null, false);
    }

    public static (bool? Online, int? Percent, bool Charging) ParseYinchenBattery(ReadOnlySpan<byte> report)
    {
        if (report.Length < 64 || report[0] != 0x04 || report[3] != 0x1A || report[4] != 0x06)
            return (null, null, false);
        int level = report[8];
        bool charging = report[9] != 0;
        if (level == 0 && !charging) return (false, null, false);
        return BatteryLevel.Valid(level) ? (true, level, charging) : (null, null, false);
    }
}
