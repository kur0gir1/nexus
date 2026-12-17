using Nexus.App.Models;
using System.Runtime.InteropServices;

namespace Nexus.App.Services;

/// <summary>
/// Renders a transparent, click-through-safe Windows 11 taskbar strip docked left of the system tray
/// showing wireless Keyboard/Mouse/Headset icons, battery %, green lightning charging state, and grayed-out zZz asleep state.
/// </summary>
public sealed class TaskbarBatteryStrip : IDisposable
{
    private const string ClassName = "NexusTaskbarBatteryStripV1";
    private const uint WsPopup = 0x80000000;
    private const uint WsExTopMost = 0x00000008;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExNoActivate = 0x08000000;
    private const uint UlwAlpha = 0x00000002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpHideWindow = 0x0080;
    private const int SwHide = 0;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const int WmMouseMove = 0x0200;
    private const int WmMouseLeave = 0x02A3;
    private const int WmTimer = 0x0113;
    private const int WmDisplayChange = 0x007E;
    private const nuint RepositionTimerId = 1;

    private static readonly WndProc StaticProc = WindowProc;
    private static bool classRegistered;
    private static nint gdiplusToken;

    private readonly Action onClick;
    private readonly Action onRightClick;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue dispatcher;
    private GCHandle selfHandle;
    private nint hwnd;
    private bool enabled = true;
    private bool hovered;
    private bool trackingLeave;
    private bool disposed;
    private Peripheral[] devices = [];

    public TaskbarBatteryStrip(Microsoft.UI.Dispatching.DispatcherQueue dispatcher, Action onClick, Action onRightClick)
    {
        this.dispatcher = dispatcher;
        this.onClick = onClick;
        this.onRightClick = onRightClick;
    }

    public static Peripheral[] SelectDisplayDevices(IEnumerable<Peripheral> list) =>
        list.Where(d => d.State == BatteryState.Asleep || (d.State == BatteryState.Available && d.Levels.Length > 0))
            .OrderByDescending(d => d.IsHid)
            .ThenBy(d => d.Kind.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) ? 0
                : d.Kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(d => d.Name)
            .Take(4)
            .ToArray();

    public static string GlyphForKind(string kind) => kind.ToLowerInvariant() switch
    {
        "keyboard" => "\uE765", // Segoe Fluent Icons: KeyboardClassic
        "mouse" => "\uE962",    // Segoe Fluent Icons: Mouse
        "headset" => "\uE7F6",  // Segoe Fluent Icons: Headphone
        _ => "\uE702"           // Devices
    };

    public void SetEnabled(bool show)
    {
        if (disposed) return;
        enabled = show;
        if (!enabled)
        {
            if (hwnd != 0) ShowWindow(hwnd, SwHide);
            return;
        }
        EnsureCreated();
        RenderAndDock();
    }

    public void Update(Peripheral[] allDevices)
    {
        if (disposed) return;
        devices = SelectDisplayDevices(allDevices);
        if (!enabled || devices.Length == 0)
        {
            if (hwnd != 0) ShowWindow(hwnd, SwHide);
            return;
        }
        EnsureCreated();
        RenderAndDock();
    }

    private void EnsureCreated()
    {
        if (hwnd != 0 || disposed) return;
        if (gdiplusToken == 0)
        {
            var input = new GdiplusStartupInput { Version = 1 };
            GdiplusStartup(out gdiplusToken, ref input, 0);
        }
        nint hInst = GetModuleHandleW(null);
        if (!classRegistered)
        {
            var wc = new WndClassEx
            {
                Size = (uint)Marshal.SizeOf<WndClassEx>(),
                WndProc = StaticProc,
                Instance = hInst,
                Cursor = LoadCursorW(0, 32649), // IDC_HAND
                ClassName = ClassName
            };
            RegisterClassExW(ref wc);
            classRegistered = true;
        }
        selfHandle = GCHandle.Alloc(this);
        hwnd = CreateWindowExW(
            WsExTopMost | WsExToolWindow | WsExLayered | WsExNoActivate,
            ClassName, "", WsPopup,
            0, 0, 1, 1, 0, 0, hInst, GCHandle.ToIntPtr(selfHandle));
        if (hwnd != 0)
            SetTimer(hwnd, RepositionTimerId, 2000, 0);
    }

    private void RenderAndDock()
    {
        if (disposed || hwnd == 0 || !enabled || devices.Length == 0) return;

        // Hide automatically when a fullscreen game or video covers the taskbar.
        if (SHQueryUserNotificationState(out int qState) == 0 && qState != 5 /* QUNS_ACCEPTS_NOTIFICATIONS */)
        {
            ShowWindow(hwnd, SwHide);
            return;
        }

        nint taskbar = FindWindowW("Shell_TrayWnd", null);
        if (taskbar == 0 || !GetWindowRect(taskbar, out var tbRect)) return;
        nint trayNotify = FindWindowExW(taskbar, 0, "TrayNotifyWnd", null);
        if (trayNotify == 0 || !GetWindowRect(trayNotify, out var tnRect)) return;

        uint dpi = GetDpiForWindow(taskbar);
        if (dpi == 0) dpi = 96;
        float scale = dpi / 96f;

        int barHeight = Math.Max(32, tbRect.Bottom - tbRect.Top);
        int itemHeight = Math.Max(28, barHeight - (int)(8 * scale));
        int paddingX = (int)(8 * scale);
        int itemGap = (int)(10 * scale);

        int[] widths = devices.Select(d => ItemWidthPx(d, scale)).ToArray();
        int width = Math.Max((int)(56 * scale), paddingX * 2 + widths.Sum() + Math.Max(0, widths.Length - 1) * itemGap);
        int height = itemHeight;
        int x = Math.Max(tbRect.Left + 8, tnRect.Left - width - (int)(4 * scale));
        int y = tbRect.Top + (barHeight - height) / 2;

        bool lightTaskbar = IsLightTaskbar();
        RenderLayeredBitmap(width, height, widths, paddingX, itemGap, scale, lightTaskbar, x, y);
        SetWindowPos(hwnd, -1 /* HWND_TOPMOST */, x, y, width, height, SwpNoActivate | SwpShowWindow);
    }

    private static int ItemWidthPx(Peripheral dev, float scale)
    {
        if (dev.State == BatteryState.Asleep) return (int)(52 * scale);
        bool charging = dev.Levels.Any(l => l.Charging);
        return (int)((charging ? 82 : 62) * scale);
    }

    private void RenderLayeredBitmap(int width, int height, int[] widths, int paddingX, int itemGap, float scale, bool lightTaskbar, int x, int y)
    {
        var bmi = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        nint screenDc = GetDC(0);
        nint memDc = CreateCompatibleDC(screenDc);
        nint dib = CreateDIBSection(memDc, ref bmi, 0, out _, 0, 0);
        if (dib == 0) { DeleteDC(memDc); ReleaseDC(0, screenDc); return; }
        nint oldBmp = SelectObject(memDc, dib);
        try
        {
            if (GdipCreateFromHDC(memDc, out nint g) == 0 && g != 0)
            {
                try
                {
                    GdipSetSmoothingMode(g, 4); // AntiAlias
                    GdipSetTextRenderingHint(g, 4); // AntiAliasGridFit
                    GdipGraphicsClear(g, 0x00000000);

                    if (hovered)
                    {
                        uint pillBg = lightTaskbar ? 0x18000000u : 0x1AFFFFFFu;
                        FillRoundedRect(g, 0, 0, width - 1, height - 1, 6 * scale, pillBg);
                    }

                    uint normalFg = lightTaskbar ? 0xFF1A1A1Au : 0xFFF3F3F3u;
                    uint asleepFg = lightTaskbar ? 0x88555555u : 0x889CA3AFu;
                    uint chargingGreen = 0xFF86EFACu;
                    uint lowRed = 0xFFF87171u;
                    uint outlineDark = 0xFF141414u;

                    GdipCreateFontFamilyFromName("Segoe Fluent Icons", 0, out nint iconFam);
                    if (iconFam == 0) GdipCreateFontFamilyFromName("Segoe MDL2 Assets", 0, out iconFam);
                    GdipCreateFontFamilyFromName("Segoe UI Variable Text", 0, out nint textFam);
                    if (textFam == 0) GdipCreateFontFamilyFromName("Segoe UI", 0, out textFam);

                    GdipCreateFont(iconFam, 15.5f * scale, 0, 2 /* UnitPixel */, out nint iconFont);
                    GdipCreateFont(textFam, 12.5f * scale, 0, 2, out nint textFont);
                    GdipCreateFont(textFam, 8.5f * scale, 1 /* Bold */, 2, out nint zSmallFont);
                    GdipCreateFont(textFam, 10.5f * scale, 1 /* Bold */, 2, out nint zBigFont);
                    GdipCreateStringFormat(0, 0, out nint fmt);
                    GdipSetStringFormatLineAlign(fmt, 1); // Center vertically

                    try
                    {
                        float slotX = paddingX;
                        for (int i = 0; i < devices.Length; i++)
                        {
                            var dev = devices[i];
                            bool asleep = dev.State == BatteryState.Asleep;
                            int pct = asleep ? 0 : dev.Levels.Min(l => l.Percent);
                            bool charging = !asleep && dev.Levels.Any(l => l.Charging);
                            uint fg = asleep ? asleepFg : (!charging && pct <= 20 ? lowRed : normalFg);

                            // 1. Device glyph (Keyboard / Mouse / Headset)
                            string glyph = GlyphForKind(dev.Kind);
                            DrawText(g, glyph, iconFont, fg, slotX, 0, 22 * scale, height, fmt);

                            if (asleep)
                            {
                                // Grayed-out stacked "zZz" right beside the dimmed icon
                                DrawText(g, "z", zSmallFont, asleepFg, slotX + 20 * scale, 2 * scale, 12 * scale, height * 0.6f, fmt);
                                DrawText(g, "Z", zBigFont, asleepFg, slotX + 27 * scale, -1 * scale, 14 * scale, height * 0.6f, fmt);
                                DrawText(g, "z", zSmallFont, asleepFg, slotX + 36 * scale, 4 * scale, 12 * scale, height * 0.6f, fmt);
                            }
                            else if (charging)
                            {
                                // Windows 11 style charging battery (green fill + white bolt with dark outline) + percentage
                                float bx = slotX + 21 * scale;
                                float by = (height - 11 * scale) / 2f;
                                DrawChargingBattery(g, bx, by, 18 * scale, 11 * scale, pct, normalFg, chargingGreen, outlineDark, scale);
                                DrawText(g, $"{pct}%", textFont, normalFg, bx + 21 * scale, 0, 38 * scale, height, fmt);
                            }
                            else
                            {
                                DrawText(g, $"{pct}%", textFont, fg, slotX + 22 * scale, 0, 40 * scale, height, fmt);
                            }
                            slotX += widths[i] + itemGap;
                        }
                    }
                    finally
                    {
                        if (fmt != 0) GdipDeleteStringFormat(fmt);
                        if (iconFont != 0) GdipDeleteFont(iconFont);
                        if (textFont != 0) GdipDeleteFont(textFont);
                        if (zSmallFont != 0) GdipDeleteFont(zSmallFont);
                        if (zBigFont != 0) GdipDeleteFont(zBigFont);
                        if (iconFam != 0) GdipDeleteFontFamily(iconFam);
                        if (textFam != 0) GdipDeleteFontFamily(textFam);
                    }
                }
                finally { GdipDeleteGraphics(g); }
            }

            var ptDst = new Point { X = x, Y = y };
            var size = new Size { W = width, H = height };
            var ptSrc = new Point { X = 0, Y = 0 };
            var blend = new BlendFunction { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, UlwAlpha);
        }
        finally
        {
            SelectObject(memDc, oldBmp);
            DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    private static void DrawChargingBattery(nint g, float x, float y, float w, float h, int pct,
        uint borderColor, uint fillGreen, uint darkOutline, float scale)
    {
        // Battery outer body (white outline like Windows 11 charging icon)
        float bodyW = w - 2.5f * scale;
        FillRoundedRect(g, x + 1.5f * scale, y + 1.5f * scale, Math.Max(2, (bodyW - 3 * scale) * Math.Clamp(pct, 15, 100) / 100f), h - 3 * scale, 1.5f * scale, fillGreen);
        StrokeRoundedRect(g, x, y, bodyW, h, 2.2f * scale, borderColor, 1.5f * scale);
        // Battery positive terminal nub
        FillRoundedRect(g, x + bodyW + 0.5f * scale, y + h * 0.28f, 2f * scale, h * 0.44f, 0.8f * scale, borderColor);

        // Centered lightning bolt (dark outline + white core, matching Windows 11 charging badge)
        float cx = x + bodyW * 0.50f;
        float cy = y + h * 0.50f;
        var bolt = new PointF[]
        {
            new(cx + 1.2f * scale, cy - 5.2f * scale),
            new(cx - 2.6f * scale, cy + 0.3f * scale),
            new(cx + 0.2f * scale, cy + 0.3f * scale),
            new(cx - 1.2f * scale, cy + 5.2f * scale),
            new(cx + 2.6f * scale, cy - 0.3f * scale),
            new(cx - 0.2f * scale, cy - 0.3f * scale)
        };
        if (GdipCreatePen1(darkOutline, 2.4f * scale, 2, out nint outlinePen) == 0 && outlinePen != 0)
        {
            GdipDrawPolygon(g, outlinePen, bolt, bolt.Length);
            GdipDeletePen(outlinePen);
        }
        if (GdipCreateSolidFill(0xFFFFFFFFu, out nint whiteBrush) == 0 && whiteBrush != 0)
        {
            GdipFillPolygon(g, whiteBrush, bolt, bolt.Length, 0);
            GdipDeleteBrush(whiteBrush);
        }
    }

    private static void DrawText(nint g, string text, nint font, uint argb, float x, float y, float w, float h, nint fmt)
    {
        if (font == 0) return;
        if (GdipCreateSolidFill(argb, out nint brush) != 0 || brush == 0) return;
        try
        {
            var rect = new RectF { X = x, Y = y, W = w, H = h };
            GdipDrawString(g, text, text.Length, font, ref rect, fmt, brush);
        }
        finally { GdipDeleteBrush(brush); }
    }

    private static void FillRoundedRect(nint g, float x, float y, float w, float h, float r, uint argb)
    {
        if (w <= 0 || h <= 0) return;
        if (GdipCreateSolidFill(argb, out nint brush) != 0 || brush == 0) return;
        nint path = CreateRoundPath(x, y, w, h, r);
        try { if (path != 0) GdipFillPath(g, brush, path); }
        finally { if (path != 0) GdipDeletePath(path); GdipDeleteBrush(brush); }
    }

    private static void StrokeRoundedRect(nint g, float x, float y, float w, float h, float r, uint argb, float width)
    {
        if (GdipCreatePen1(argb, width, 2, out nint pen) != 0 || pen == 0) return;
        nint path = CreateRoundPath(x, y, w, h, r);
        try { if (path != 0) GdipDrawPath(g, pen, path); }
        finally { if (path != 0) GdipDeletePath(path); GdipDeletePen(pen); }
    }

    private static nint CreateRoundPath(float x, float y, float w, float h, float r)
    {
        float d = Math.Min(r * 2, Math.Min(w, h));
        if (GdipCreatePath(0, out nint path) != 0 || path == 0) return 0;
        GdipAddPathArc(path, x, y, d, d, 180, 90);
        GdipAddPathArc(path, x + w - d, y, d, d, 270, 90);
        GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0, 90);
        GdipAddPathArc(path, x, y + h - d, d, d, 90, 90);
        GdipClosePathFigure(path);
        return path;
    }

    private static bool IsLightTaskbar()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    private static nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == 0x0001 /* WM_CREATE */)
        {
            var cs = Marshal.PtrToStructure<CreateStruct>(lParam);
            SetWindowLongPtrW(hwnd, -21 /* GWLP_USERDATA */, cs.CreateParams);
            return 0;
        }
        nint ptr = GetWindowLongPtrW(hwnd, -21);
        if (ptr != 0)
        {
            var self = GCHandle.FromIntPtr(ptr).Target as TaskbarBatteryStrip;
            if (self != null && !self.disposed)
            {
                switch (msg)
                {
                    case WmTimer:
                    case WmDisplayChange:
                        self.RenderAndDock();
                        return 0;
                    case WmMouseMove:
                        if (!self.hovered)
                        {
                            self.hovered = true;
                            self.RenderAndDock();
                        }
                        if (!self.trackingLeave)
                        {
                            self.trackingLeave = true;
                            var tme = new TrackMouseEvent { Size = (uint)Marshal.SizeOf<TrackMouseEvent>(), Flags = 2 /* TME_LEAVE */, Hwnd = hwnd };
                            TrackMouseEventNative(ref tme);
                        }
                        return 0;
                    case WmMouseLeave:
                        self.hovered = false;
                        self.trackingLeave = false;
                        self.RenderAndDock();
                        return 0;
                    case WmLButtonUp:
                        self.dispatcher.TryEnqueue(() => self.onClick());
                        return 0;
                    case WmRButtonUp:
                        self.dispatcher.TryEnqueue(() => self.onRightClick());
                        return 0;
                }
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (hwnd != 0)
        {
            KillTimer(hwnd, RepositionTimerId);
            DestroyWindow(hwnd);
            hwnd = 0;
        }
        if (selfHandle.IsAllocated) selfHandle.Free();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct RectF { public float X, Y, W, H; }
    [StructLayout(LayoutKind.Sequential)] private struct PointF(float x, float y) { public float X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] private struct GdiplusStartupInput { public uint Version; public nint Callback; public int SuppressBackgroundThread, SuppressExternalCodecs; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfoHeader { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct CreateStruct { public nint CreateParams, Instance, Menu, Parent; public int Cy, Cx, Y, X, Style; public nint Name, Class; public uint ExStyle; }
    [StructLayout(LayoutKind.Sequential)] private struct TrackMouseEvent { public uint Size, Flags; public nint Hwnd; public uint HoverTime; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint Size, Style;
        public WndProc WndProc;
        public int ClsExtra, WndExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public nint IconSm;
    }

    private delegate nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WndClassEx wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string? cls, string? name);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, ref Point pptDst, ref Size psize, nint hdcSrc, ref Point pptSrc, uint crKey, ref BlendFunction pblend, uint flags);
    [DllImport("user32.dll")] private static extern nuint SetTimer(nint hwnd, nuint id, uint elapse, nint proc);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint hwnd, nuint id);
    [DllImport("user32.dll", EntryPoint = "TrackMouseEvent")] private static extern bool TrackMouseEventNative(ref TrackMouseEvent tme);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint hwnd, int idx, nint val);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd, int idx);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader bmi, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdiplus.dll")] private static extern int GdiplusStartup(out nint token, ref GdiplusStartupInput input, nint output);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateFromHDC(nint hdc, out nint graphics);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteGraphics(nint graphics);
    [DllImport("gdiplus.dll")] private static extern int GdipSetSmoothingMode(nint graphics, int mode);
    [DllImport("gdiplus.dll")] private static extern int GdipSetTextRenderingHint(nint graphics, int hint);
    [DllImport("gdiplus.dll")] private static extern int GdipGraphicsClear(nint graphics, uint color);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] private static extern int GdipCreateFontFamilyFromName(string name, nint col, out nint fam);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteFontFamily(nint fam);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateFont(nint fam, float size, int style, int unit, out nint font);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteFont(nint font);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateStringFormat(int attr, ushort lang, out nint fmt);
    [DllImport("gdiplus.dll")] private static extern int GdipSetStringFormatLineAlign(nint fmt, int align);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteStringFormat(nint fmt);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateSolidFill(uint color, out nint brush);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteBrush(nint brush);
    [DllImport("gdiplus.dll")] private static extern int GdipCreatePen1(uint color, float width, int unit, out nint pen);
    [DllImport("gdiplus.dll")] private static extern int GdipDeletePen(nint pen);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] private static extern int GdipDrawString(nint g, string text, int len, nint font, ref RectF rect, nint fmt, nint brush);
    [DllImport("gdiplus.dll")] private static extern int GdipCreatePath(int mode, out nint path);
    [DllImport("gdiplus.dll")] private static extern int GdipDeletePath(nint path);
    [DllImport("gdiplus.dll")] private static extern int GdipAddPathArc(nint path, float x, float y, float w, float h, float start, float sweep);
    [DllImport("gdiplus.dll")] private static extern int GdipClosePathFigure(nint path);
    [DllImport("gdiplus.dll")] private static extern int GdipFillPath(nint g, nint brush, nint path);
    [DllImport("gdiplus.dll")] private static extern int GdipDrawPath(nint g, nint pen, nint path);
    [DllImport("gdiplus.dll")] private static extern int GdipFillPolygon(nint g, nint brush, PointF[] pts, int count, int mode);
    [DllImport("gdiplus.dll")] private static extern int GdipDrawPolygon(nint g, nint pen, PointF[] pts, int count);
}
