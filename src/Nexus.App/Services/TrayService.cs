using Microsoft.UI.Xaml;
using Nexus.App.Models;
using System.Runtime.InteropServices;

namespace Nexus.App.Services;

/// <summary>Owns notification-area icons (main NEXUS icon plus up to 4 live wireless battery badges).</summary>
public sealed class TrayService : IDisposable
{
    private const uint Callback = 0x8000 + 0x385;
    private const uint MainId = 0x4E58;
    private const uint DeviceIdBase = 0x4E60;
    private const int MaxDeviceIcons = 4;
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private const uint Message = 1, Icon = 2, Tip = 4, Info = 16, ShowTip = 128;
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private static readonly SubclassProc Hook = OnMessage;

    private readonly nint hwnd;
    private readonly Action show;
    private readonly Action showDevices;
    private readonly Action exit;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue dispatcher;
    private GCHandle owner;
    private bool visible;
    private bool disposed;
    private string tooltip = "NEXUS";
    private Peripheral[] lastDevices = [];
    private readonly (uint Id, nint IconHandle, string Tip)[] deviceSlots = new (uint, nint, string)[MaxDeviceIcons];
    private int activeDeviceCount;

    public TrayService(Window window, Action show, Action showDevices, Action exit)
    {
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        dispatcher = window.DispatcherQueue;
        this.show = show;
        this.showDevices = showDevices;
        this.exit = exit;
    }

    private bool EnsureHook()
    {
        if (disposed || hwnd == 0) return false;
        if (owner.IsAllocated) return true;
        owner = GCHandle.Alloc(this);
        if (!SetWindowSubclass(hwnd, Hook, MainId, (nuint)GCHandle.ToIntPtr(owner)))
        {
            owner.Free();
            return false;
        }
        return true;
    }

    public bool TryShow(string summary)
    {
        if (!EnsureHook()) return false;
        tooltip = Clip(summary, 127);
        var data = Data(MainId, Tip | ShowTip);
        data.Tip = tooltip;
        if (visible && Shell_NotifyIconW(Modify, ref data)) return true;
        visible = false;
        data.Flags |= Message | Icon;
        data.Callback = Callback;
        data.Icon = SendMessageW(hwnd, 0x007F, 2, 0);
        if (data.Icon == 0) data.Icon = LoadIconW(0, 32512);
        if (data.Icon == 0 || !Shell_NotifyIconW(Add, ref data)) return false;
        data.Version = 4;
        if (!Shell_NotifyIconW(SetVersion, ref data))
        {
            Shell_NotifyIconW(Delete, ref data);
            return false;
        }
        return visible = true;
    }

    public void UpdateDeviceIcons(Peripheral[] devices)
    {
        if (disposed || hwnd == 0) return;
        lastDevices = devices;
        var candidates = devices
            .Where(d => d.State == BatteryState.Asleep || (d.State == BatteryState.Available && d.Levels.Length > 0))
            .OrderByDescending(d => d.IsHid)
            .ThenByDescending(d => d.State == BatteryState.Available)
            .ThenBy(d => d.Name)
            .Take(MaxDeviceIcons)
            .ToArray();

        if (candidates.Length > 0 && !EnsureHook()) return;

        for (int i = 0; i < MaxDeviceIcons; i++)
        {
            uint id = DeviceIdBase + (uint)i;
            if (i < candidates.Length)
            {
                var dev = candidates[i];
                bool asleep = dev.State == BatteryState.Asleep;
                int? pct = asleep ? null : dev.Levels.Min(l => l.Percent);
                bool charging = !asleep && dev.Levels.Any(l => l.Charging);
                string tip = Clip(FormatDeviceTip(dev), 127);
                nint newIcon = CreateBatteryBadgeIcon(pct, charging, asleep);
                if (newIcon == 0) continue;

                var prev = deviceSlots[i];
                var data = Data(id, Message | Icon | Tip | ShowTip);
                data.Callback = Callback;
                data.Icon = newIcon;
                data.Tip = tip;

                bool existed = i < activeDeviceCount && prev.IconHandle != 0;
                bool ok = existed ? Shell_NotifyIconW(Modify, ref data) : AddIcon(ref data);
                if (!ok && existed) ok = AddIcon(ref data);
                if (ok)
                {
                    if (prev.IconHandle != 0) DestroyIcon(prev.IconHandle);
                    deviceSlots[i] = (id, newIcon, tip);
                }
                else
                {
                    DestroyIcon(newIcon);
                }
            }
            else if (deviceSlots[i].IconHandle != 0)
            {
                var del = Data(id, 0);
                Shell_NotifyIconW(Delete, ref del);
                DestroyIcon(deviceSlots[i].IconHandle);
                deviceSlots[i] = default;
            }
        }
        activeDeviceCount = candidates.Length;
    }

    private static bool AddIcon(ref NotifyData data)
    {
        if (!Shell_NotifyIconW(Add, ref data)) return false;
        data.Version = 4;
        if (!Shell_NotifyIconW(SetVersion, ref data))
        {
            Shell_NotifyIconW(Delete, ref data);
            return false;
        }
        return true;
    }

    public static string FormatDeviceTip(Peripheral device)
    {
        if (device.State == BatteryState.Asleep) return $"{device.Name} · Asleep";
        if (device.State == BatteryState.Available && device.Levels.Length > 0)
            return $"{device.Name} · {string.Join(", ", device.Levels.Select(l => l.Label))}";
        return $"{device.Name} · {device.Connection}";
    }

    public bool TryNotify(string title, string message)
    {
        if (!visible || disposed) return false;
        var data = Data(MainId, Info);
        data.Title = Clip(title, 63);
        data.Info = Clip(message, 255);
        data.InfoFlags = 0x81;
        return Shell_NotifyIconW(Modify, ref data);
    }

    public void HideMain()
    {
        if (!visible) return;
        visible = false;
        var data = Data(MainId, 0);
        Shell_NotifyIconW(Delete, ref data);
    }

    public void Hide()
    {
        HideMain();
        for (int i = 0; i < MaxDeviceIcons; i++)
        {
            if (deviceSlots[i].IconHandle == 0) continue;
            var del = Data(DeviceIdBase + (uint)i, 0);
            Shell_NotifyIconW(Delete, ref del);
            DestroyIcon(deviceSlots[i].IconHandle);
            deviceSlots[i] = default;
        }
        activeDeviceCount = 0;
    }

    public void Dispose()
    {
        Hide();
        disposed = true;
        if (owner.IsAllocated && RemoveWindowSubclass(hwnd, Hook, MainId)) owner.Free();
    }

    private static string Clip(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private NotifyData Data(uint id, uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyData>(),
        Hwnd = hwnd,
        Id = id,
        Flags = flags,
        Tip = "",
        Info = "",
        Title = ""
    };

    private static nint OnMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint reference)
    {
        try
        {
            var tray = (TrayService)GCHandle.FromIntPtr((nint)reference).Target!;
            if (message == 0x0082) tray.Dispose();
            else if (!tray.disposed)
            {
                if (message == TaskbarCreated && TaskbarCreated != 0)
                {
                    if (tray.visible)
                    {
                        tray.visible = false;
                        if (!tray.TryShow(tray.tooltip)) tray.dispatcher.TryEnqueue(() => tray.show());
                    }
                    if (tray.lastDevices.Length > 0)
                    {
                        tray.activeDeviceCount = 0;
                        tray.UpdateDeviceIcons(tray.lastDevices);
                    }
                }
                if (message == Callback)
                {
                    uint iconId = (uint)lParam >> 16;
                    bool isMain = iconId == MainId;
                    bool isDevice = iconId >= DeviceIdBase && iconId < DeviceIdBase + MaxDeviceIcons;
                    if (isMain || isDevice)
                    {
                        switch ((uint)lParam & 0xffff)
                        {
                            case 0x0400:
                            case 0x0401:
                            case 0x0405:
                                tray.dispatcher.TryEnqueue(() => { if (isDevice) tray.showDevices(); else tray.show(); });
                                break;
                            case 0x007B:
                                tray.Menu(unchecked((short)wParam), unchecked((short)(wParam >> 16)));
                                break;
                        }
                        return 0;
                    }
                }
            }
        }
        catch (Exception) { }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Menu(int x, int y)
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            foreach (var dev in lastDevices.Where(d => d.State is BatteryState.Available or BatteryState.Asleep).Take(6))
                AppendMenuW(menu, 0x0001 /* MF_GRAYED */, 0, FormatDeviceTip(dev));
            if (lastDevices.Any(d => d.State is BatteryState.Available or BatteryState.Asleep))
                AppendMenuW(menu, 0x0800 /* MF_SEPARATOR */, 0, "");
            if (!AppendMenuW(menu, 0, 1, "Open NEXUS") || !AppendMenuW(menu, 0, 3, "Open Devices") || !AppendMenuW(menu, 0, 2, "Exit NEXUS")) return;
            SetForegroundWindow(hwnd);
            var selection = TrackPopupMenu(menu, 0x102, x, y, 0, hwnd, 0);
            PostMessageW(hwnd, 0, 0, 0);
            if (selection == 1) dispatcher.TryEnqueue(() => show());
            if (selection == 3) dispatcher.TryEnqueue(() => showDevices());
            if (selection == 2) dispatcher.TryEnqueue(() => exit());
        }
        finally { DestroyMenu(menu); }
    }

    // Crisp 16x16 32-bit BGRA badge icon: numeric % (0-99/FF), green bar for Charging, "ZZ" for Asleep.
    private static nint CreateBatteryBadgeIcon(int? percent, bool charging, bool asleep)
    {
        const int Size = 16;
        uint bg = asleep ? 0xFF3E4451u
            : charging ? 0xFF15803Du
            : percent is <= 20 ? 0xFFC81E1Eu
            : percent is <= 50 ? 0xFFB45309u
            : 0xFF1F2937u;
        uint border = charging ? 0xFF4ADE80u : asleep ? 0xFF9CA3AFu : 0xFFE5E7EBu;
        uint fg = 0xFFFFFFFFu;

        var pixels = new uint[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                bool corner = (x == 0 || x == Size - 1) && (y == 0 || y == Size - 1);
                if (corner) { pixels[y * Size + x] = 0; continue; }
                bool edge = x == 0 || x == Size - 1 || y == 0 || y == Size - 1;
                pixels[y * Size + x] = edge ? border : bg;
            }

        if (charging)
        {
            for (int x = 2; x < Size - 2; x++) pixels[(Size - 3) * Size + x] = 0xFF86EFACu;
        }

        string text = asleep ? "ZZ" : percent >= 100 ? "FL" : $"{Math.Clamp(percent ?? 0, 0, 99):00}";
        DrawGlyph(pixels, Size, text[0], 3, 4, fg);
        DrawGlyph(pixels, Size, text[1], 9, 4, fg);

        var bmi = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = Size, Height = -Size, Planes = 1, BitCount = 32 };
        nint colorBmp = CreateDIBSection(0, ref bmi, 0, out nint bits, 0, 0);
        if (colorBmp == 0 || bits == 0) return 0;
        nint maskBmp = CreateBitmap(Size, Size, 1, 1, null);
        if (maskBmp == 0) { DeleteObject(colorBmp); return 0; }
        try
        {
            Marshal.Copy(MemoryMarshal.Cast<uint, int>(pixels).ToArray(), 0, bits, pixels.Length);
            var info = new IconInfo { IsIcon = true, ColorBitmap = colorBmp, MaskBitmap = maskBmp };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            DeleteObject(colorBmp);
            DeleteObject(maskBmp);
        }
    }

    // Compact 4x7 pixel glyphs for crisp 16x16 tray readability.
    private static void DrawGlyph(uint[] pixels, int stride, char ch, int ox, int oy, uint color)
    {
        byte[] rows = ch switch
        {
            '0' => [0b0110, 0b1001, 0b1001, 0b1001, 0b1001, 0b1001, 0b0110],
            '1' => [0b0010, 0b0110, 0b0010, 0b0010, 0b0010, 0b0010, 0b0111],
            '2' => [0b0110, 0b1001, 0b0001, 0b0010, 0b0100, 0b1000, 0b1111],
            '3' => [0b1110, 0b0001, 0b0001, 0b0110, 0b0001, 0b0001, 0b1110],
            '4' => [0b1001, 0b1001, 0b1001, 0b1111, 0b0001, 0b0001, 0b0001],
            '5' => [0b1111, 0b1000, 0b1110, 0b0001, 0b0001, 0b1001, 0b0110],
            '6' => [0b0110, 0b1000, 0b1110, 0b1001, 0b1001, 0b1001, 0b0110],
            '7' => [0b1111, 0b0001, 0b0010, 0b0010, 0b0100, 0b0100, 0b0100],
            '8' => [0b0110, 0b1001, 0b1001, 0b0110, 0b1001, 0b1001, 0b0110],
            '9' => [0b0110, 0b1001, 0b1001, 0b0111, 0b0001, 0b0001, 0b0110],
            'Z' => [0b1111, 0b0001, 0b0010, 0b0100, 0b1000, 0b1000, 0b1111],
            'F' => [0b1111, 0b1000, 0b1000, 0b1110, 0b1000, 0b1000, 0b1000],
            'L' => [0b1000, 0b1000, 0b1000, 0b1000, 0b1000, 0b1000, 0b1111],
            _ => [0, 0, 0, 0, 0, 0, 0]
        };
        for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < 4; c++)
                if ((rows[r] & (1 << (3 - c))) != 0)
                    pixels[(oy + r) * stride + (ox + c)] = color;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size;
        public nint Hwnd;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public bool IsIcon;
        public int XHotspot, YHotspot;
        public nint MaskBitmap, ColorBitmap;
    }

    private delegate nint SubclassProc(nint window, uint message, nuint w, nint l, nuint id, nuint data);

    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassProc hook, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint window, SubclassProc hook, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nuint w, nint l);
    [DllImport("shell32.dll")] private static extern bool Shell_NotifyIconW(uint message, ref NotifyData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader bmi, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int w, int h, uint planes, uint bpp, byte[]? bits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string label);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
}
