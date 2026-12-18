using Microsoft.UI.Xaml;
using Nexus.App.Models;
using System.Runtime.InteropServices;

namespace Nexus.App.Services;

/// <summary>Owns the single NEXUS notification-area icon and its quick menu.</summary>
public sealed class TrayService : IDisposable
{
    private const uint Callback = 0x8000 + 0x385;
    private const uint MainId = 0x4E58;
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
        var data = Data(Tip | ShowTip);
        data.Tip = tooltip;
        if (visible && Shell_NotifyIconW(Modify, ref data)) return true;
        visible = false;
        data.Flags |= Message | Icon;
        data.Callback = Callback;
        data.Icon = SendMessageW(hwnd, 0x007F, 2, 0);
        // The .NET application icon is the shared 32512 resource in the app host.
        if (data.Icon == 0) data.Icon = LoadIconW(GetModuleHandleW(null), 32512);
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

    public void SetDeviceSummary(Peripheral[] devices)
    {
        if (disposed) return;
        lastDevices = devices;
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
        var data = Data(Info);
        data.Title = Clip(title, 63);
        data.Info = Clip(message, 255);
        data.InfoFlags = 0x81;
        return Shell_NotifyIconW(Modify, ref data);
    }

    public void HideMain()
    {
        if (!visible) return;
        visible = false;
        var data = Data(0);
        Shell_NotifyIconW(Delete, ref data);
    }

    public void Hide() => HideMain();

    public void Dispose()
    {
        Hide();
        disposed = true;
        if (owner.IsAllocated && RemoveWindowSubclass(hwnd, Hook, MainId)) owner.Free();
    }

    private static string Clip(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private NotifyData Data(uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyData>(),
        Hwnd = hwnd,
        Id = MainId,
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
            else if (!tray.disposed && tray.visible)
            {
                if (message == TaskbarCreated && TaskbarCreated != 0)
                {
                    tray.visible = false;
                    if (!tray.TryShow(tray.tooltip)) tray.dispatcher.TryEnqueue(() => tray.show());
                }
                if (message == Callback && (((uint)lParam >> 16) == MainId))
                {
                    switch ((uint)lParam & 0xffff)
                    {
                        case 0x0400:
                        case 0x0401:
                        case 0x0405:
                            tray.dispatcher.TryEnqueue(() => tray.show());
                            break;
                        case 0x007B:
                            tray.Menu(unchecked((short)wParam), unchecked((short)(wParam >> 16)));
                            break;
                    }
                    return 0;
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

    private delegate nint SubclassProc(nint window, uint message, nuint w, nint l, nuint id, nuint data);

    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassProc hook, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint window, SubclassProc hook, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nuint w, nint l);
    [DllImport("shell32.dll")] private static extern bool Shell_NotifyIconW(uint message, ref NotifyData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string label);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
}
