using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;

namespace Nexus.App.Services;

/// <summary>Owns one notification-area icon. Construct and dispose on the window thread.</summary>
public sealed class TrayService : IDisposable
{
    private const uint Callback = 0x8000 + 0x385;
    private const uint Id = 0x4E58;
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;
    private const uint Message = 1, Icon = 2, Tip = 4, Info = 16, ShowTip = 128;
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private static readonly SubclassProc Hook = OnMessage;

    private readonly nint hwnd;
    private readonly Action show;
    private readonly Action exit;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue dispatcher;
    private GCHandle owner;
    private bool visible;
    private bool disposed;
    private string tooltip = "NEXUS";

    public TrayService(Window window, Action show, Action exit)
    {
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        dispatcher = window.DispatcherQueue;
        this.show = show;
        this.exit = exit;
    }

    public bool TryShow(string summary)
    {
        if (disposed || hwnd == 0) return false;
        if (!owner.IsAllocated)
        {
            // The GC handle keeps this instance alive while native code can invoke Hook.
            owner = GCHandle.Alloc(this);
            if (!SetWindowSubclass(hwnd, Hook, Id, (nuint)GCHandle.ToIntPtr(owner)))
            {
                owner.Free();
                return false;
            }
        }

        tooltip = Clip(summary, 127);
        var data = Data(Tip | ShowTip);
        data.Tip = tooltip;
        if (visible && Shell_NotifyIconW(Modify, ref data)) return true;
        visible = false;
        data.Flags |= Message | Icon;
        data.Callback = Callback;
        // These are shared icons owned by the window or user32.
        data.Icon = SendMessageW(hwnd, 0x007F, 2, 0); // WM_GETICON, ICON_SMALL2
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

    public bool TryNotify(string title, string message)
    {
        if (!visible || disposed) return false;
        var data = Data(Info);
        data.Title = Clip(title, 63);
        data.Info = Clip(message, 255);
        data.InfoFlags = 0x81; // NIIF_INFO | NIIF_RESPECT_QUIET_TIME
        return Shell_NotifyIconW(Modify, ref data);
    }

    public void Hide()
    {
        if (!visible) return;
        visible = false;
        var data = Data(0);
        Shell_NotifyIconW(Delete, ref data);
    }

    public void Dispose()
    {
        Hide();
        disposed = true;
        if (owner.IsAllocated && RemoveWindowSubclass(hwnd, Hook, Id)) owner.Free();
    }

    private static string Clip(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private NotifyData Data(uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyData>(),
        Hwnd = hwnd,
        Id = Id,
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
            if (message == 0x0082) tray.Dispose(); // WM_NCDESTROY
            else if (!tray.disposed && tray.visible)
            {
                if (message == TaskbarCreated && TaskbarCreated != 0)
                {
                    tray.visible = false;
                    // Keep a hidden app reachable even if Explorer cannot restore the icon.
                    if (!tray.TryShow(tray.tooltip)) tray.dispatcher.TryEnqueue(() => tray.show());
                }
                if (message == Callback && (((uint)lParam >> 16) == Id))
                {
                    switch ((uint)lParam & 0xffff)
                    {
                        case 0x0400: // NIN_SELECT
                        case 0x0401: // NIN_KEYSELECT
                        case 0x0405: // NIN_BALLOONUSERCLICK
                            tray.dispatcher.TryEnqueue(() => tray.show());
                            break;
                        case 0x007B: // WM_CONTEXTMENU
                            tray.Menu(unchecked((short)wParam), unchecked((short)(wParam >> 16)));
                            break;
                    }
                    return 0;
                }
            }
        }
        catch (Exception) { /* Never propagate managed exceptions through the native window procedure. */ }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Menu(int x, int y)
    {
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            if (!AppendMenuW(menu, 0, 1, "Open NEXUS") || !AppendMenuW(menu, 0, 2, "Exit NEXUS")) return;
            SetForegroundWindow(hwnd);
            var selection = TrackPopupMenu(menu, 0x102, x, y, 0, hwnd, 0);
            PostMessageW(hwnd, 0, 0, 0);
            if (selection == 1) dispatcher.TryEnqueue(() => show());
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nuint w, nint l);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint instance, nint name);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string label);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
}
