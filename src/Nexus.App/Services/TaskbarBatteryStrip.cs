using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Nexus.App.Models;

namespace Nexus.App.Services;

/// <summary>
/// Native Windows 11 taskbar strip docked as a layered child window (WS_CHILD | WS_EX_LAYERED)
/// of Shell_TrayWnd left of TrayNotifyWnd, inspired by Wireless-Device-Battery-Monitor (BatteryHub).
/// Shows wireless Keyboard/Mouse/Headset glyphs, battery %, Windows 11 green charging bolt,
/// and grayed-out zZz asleep state without ever floating over fullscreen apps or menus.
/// </summary>
public sealed class TaskbarBatteryStrip : IDisposable
{
    private const string ClassName = "NexusTaskbarBatteryStripV2";
    private const uint WsChild = 0x40000000;
    private const uint WsClipSiblings = 0x04000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsExTopMost = 0x00000008;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExLayoutRtl = 0x00400000;
    private const uint WsExNoActivate = 0x08000000;
    private const uint UlwAlpha = 0x00000002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int SwHide = 0;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int GwlpUserData = -21;
    private const uint GwHwndNext = 2;
    private const uint GwHwndPrev = 3;
    private const uint GwChild = 5;
    private const int WmCreate = 0x0001;
    private const int WmDisplayChange = 0x007E;
    private const int WmMouseMove = 0x0200;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const int WmMouseLeave = 0x02A3;

    private static readonly WndProc StaticProc = WindowProc;
    private static bool classRegistered;
    private static nint gdiplusToken;

    private readonly Action onClick;
    private readonly Action onRightClick;
    private readonly DispatcherQueue dispatcher;
    private readonly DispatcherQueueTimer watchdog;
    private GCHandle selfHandle;
    private nint hwnd;
    private nint taskbar;
    private bool enabled = true;
    private bool hovered;
    private bool trackingLeave;
    private bool disposed;
    private bool painted;
    private bool lastLight;
    private uint lastDpi;
    private int paintedW;
    private int paintedH;
    private int lastBarH;
    private int lastLeft = -1;
    private int lastWidth = -1;
    private Rect lastBar;
    private Rect lastTray;
    private Peripheral[] devices = [];

    public TaskbarBatteryStrip(DispatcherQueue dispatcher, Action onClick, Action onRightClick)
    {
        this.dispatcher = dispatcher;
        this.onClick = onClick;
        this.onRightClick = onRightClick;
        watchdog = dispatcher.CreateTimer();
        watchdog.Interval = TimeSpan.FromMilliseconds(1000);
        watchdog.Tick += (_, _) => OnWatchdogTick();
    }

    public static Peripheral[] SelectDisplayDevices(IEnumerable<Peripheral> list) =>
        list.Where(d => d.State == BatteryState.Asleep || (d.State == BatteryState.Available && d.Levels.Length > 0))
            .OrderByDescending(d => d.IsHid)
            .ThenBy(d => d.Kind.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) ? 0
                : d.Kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(d => d.Name)
            .Take(4)
            .ToArray();

    /// <summary>
    /// Recovers horizontal widget placement when custom taskbars report broken tray geometry
    /// so the strip never jumps to x=0 over the Start button (matches BatteryHub's RecoverHorizontalWidgetX).
    /// </summary>
    public static int RecoverHorizontalWidgetX(int desired, int widgetWidth, int barWidth, int trayWidth, int lastGoodX, int gap)
    {
        int rightmost = Math.Max(0, barWidth - widgetWidth);
        if (desired >= 0 && desired <= rightmost) return desired;
        if (lastGoodX >= 0 && lastGoodX <= rightmost) return lastGoodX;
        if (trayWidth > 0 && trayWidth < barWidth)
            return Math.Clamp(barWidth - trayWidth - widgetWidth - gap, 0, rightmost);
        return Math.Clamp(desired, 0, rightmost);
    }

    public void SetEnabled(bool show)
    {
        if (disposed) return;
        enabled = show;
        if (!enabled)
        {
            watchdog.Stop();
            HideStrip();
            return;
        }
        if (devices.Length > 0)
        {
            SyncStrip(forceRepaint: true);
            if (!watchdog.IsRunning) watchdog.Start();
        }
    }

    public void Update(Peripheral[] allDevices)
    {
        if (disposed) return;
        devices = SelectDisplayDevices(allDevices);
        if (!enabled || devices.Length == 0)
        {
            watchdog.Stop();
            HideStrip();
            return;
        }
        SyncStrip(forceRepaint: true);
        if (!watchdog.IsRunning) watchdog.Start();
    }

    private void OnWatchdogTick()
    {
        if (disposed || !enabled || devices.Length == 0)
        {
            watchdog.Stop();
            return;
        }
        SyncStrip(forceRepaint: false);
    }

    private void SyncStrip(bool forceRepaint)
    {
        if (disposed || !enabled || devices.Length == 0) return;

        // Attach or re-attach if Explorer restarted or taskbar handle changed.
        nint currentBar = FindWindowW("Shell_TrayWnd", null);
        if (currentBar == 0 || !IsWindow(currentBar) || !IsTaskbarShown(currentBar))
        {
            HideStrip();
            return;
        }
        if (hwnd == 0 || !IsWindow(hwnd) || taskbar != currentBar)
        {
            DestroyStripWindow();
            if (!CreateStripWindow(currentBar)) return;
            forceRepaint = true;
        }

        if (!GetWindowRect(taskbar, out var bar) || !GetClientRect(taskbar, out var client)) return;
        int clientW = client.Right - client.Left;
        int clientH = client.Bottom - client.Top;
        if (clientW <= 0 || clientH <= 0) return;
        if (bar.Bottom - bar.Top > bar.Right - bar.Left)
        {
            // shortcut: vertical taskbar layout not implemented, hide rather than misplace.
            HideStrip();
            return;
        }

        uint dpi = GetDpiForWindow(taskbar);
        if (dpi == 0) dpi = 96;
        bool light = IsLightTaskbar();

        if (forceRepaint || !painted || dpi != lastDpi || clientH != lastBarH || light != lastLight)
        {
            lastDpi = dpi;
            lastBarH = clientH;
            lastLight = light;
            PaintSurface(clientH, dpi / 96f, light);
            lastWidth = -1; // force reposition with updated surface size
        }

        if (!painted || paintedW <= 0 || paintedH <= 0) return;
        Reposition(bar, client, dpi / 96f);
    }

    private bool CreateStripWindow(nint bar)
    {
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
        if (!selfHandle.IsAllocated) selfHandle = GCHandle.Alloc(this);

        // Parent directly to Shell_TrayWnd as WS_CHILD | WS_CLIPSIBLINGS + WS_EX_LAYERED | WS_EX_NOACTIVATE.
        hwnd = CreateWindowExW(
            WsExNoActivate | WsExLayered,
            ClassName, "",
            WsChild | WsClipSiblings,
            0, 0, 1, 1,
            bar, 0, hInst, GCHandle.ToIntPtr(selfHandle));
        if (hwnd == 0) return false;
        taskbar = bar;
        lastLeft = -1;
        lastWidth = -1;
        painted = false;
        return true;
    }

    private void Reposition(Rect bar, Rect client, float scale)
    {
        nint tray = FindWindowExW(taskbar, 0, "TrayNotifyWnd", null);
        if (tray == 0 || !GetWindowRect(tray, out var tr)) return;
        if (tr.Right <= tr.Left || tr.Bottom <= tr.Top) return;
        if (tr.Right <= bar.Left || tr.Left >= bar.Right || tr.Bottom <= bar.Top || tr.Top >= bar.Bottom) return;

        bool rtl = ((ulong)GetWindowLongPtrW(taskbar, GwlExStyle) & WsExLayoutRtl) != 0;
        int edge = rtl ? tr.Right : tr.Left;

        // Step past Windows 10/11 News & Interests / Weather child windows when present beside the tray.
        if (!rtl)
        {
            foreach (string cls in new[] { "ShellFeedsTaskbarViewWindow", "DynamicContent2" })
            {
                nint feeds = FindWindowExW(taskbar, 0, cls, null);
                if (feeds != 0 && IsWindowVisible(feeds) && GetWindowRect(feeds, out var fr) && fr.Left < edge && fr.Right > fr.Left)
                    edge = fr.Left;
            }
        }

        // Step past any third-party widgets docked on the taskbar (e.g. TrafficMonitor, other strips).
        edge = StepPastOtherWidgets(taskbar, edge, bar, rtl, scale);

        var anchor = new Point { X = edge, Y = bar.Top };
        ScreenToClient(taskbar, ref anchor);
        int gap = Math.Max(2, (int)Math.Round(2 * scale));
        int left = anchor.X - paintedW - gap;
        left = RecoverHorizontalWidgetX(left, paintedW, client.Right - client.Left, tr.Right - tr.Left, lastLeft, gap);

        bool covered = CoveredByVisibleSibling(hwnd);
        if (!covered && IsOwnVisible(hwnd) && tr == lastTray && bar == lastBar && lastWidth == paintedW && lastLeft == left)
            return;

        lastTray = tr;
        lastBar = bar;
        lastWidth = paintedW;
        lastLeft = left;
        SetWindowPos(hwnd, 0 /* HWND_TOP */, left, 0, paintedW, paintedH, SwpNoActivate | SwpShowWindow);
    }

    private static int StepPastOtherWidgets(nint taskbar, int edge, Rect bar, bool rtl, float scale)
    {
        GetWindowThreadProcessId(taskbar, out uint explorerPid);
        uint selfPid = (uint)Environment.ProcessId;
        int barSpan = bar.Right - bar.Left;
        var others = new List<Rect>();

        void Consider(nint w, bool topLevel)
        {
            if (w == 0 || !IsWindowVisible(w)) return;
            GetWindowThreadProcessId(w, out uint pid);
            if (pid == explorerPid || pid == selfPid || !GetWindowRect(w, out var r)) return;
            if (r.Right <= r.Left || r.Bottom <= r.Top) return;
            if (topLevel)
            {
                if (((ulong)GetWindowLongPtrW(w, GwlExStyle) & WsExTopMost) == 0) return;
                if (r.Left < bar.Left || r.Right > bar.Right || r.Top < bar.Top || r.Bottom > bar.Bottom) return;
            }
            if (r.Right - r.Left > barSpan / 3) return;
            others.Add(r);
        }

        for (nint c = GetWindow(taskbar, GwChild); c != 0; c = GetWindow(c, GwHwndNext)) Consider(c, false);
        for (nint w = GetTopWindow(0); w != 0; w = GetWindow(w, GwHwndNext)) Consider(w, true);

        int marginNear = (int)Math.Round(16 * scale);
        int marginFar = (int)Math.Round(4 * scale);
        for (int pass = 0; pass < 8; pass++)
        {
            bool moved = false;
            foreach (var r in others)
            {
                if (r.Bottom <= bar.Top || r.Top >= bar.Bottom) continue;
                if (!rtl && r.Right >= edge - marginNear && r.Right <= edge + marginFar && r.Left < edge)
                {
                    edge = r.Left;
                    moved = true;
                }
                else if (rtl && r.Left <= edge + marginNear && r.Left >= edge - marginFar && r.Right > edge)
                {
                    edge = r.Right;
                    moved = true;
                }
            }
            if (!moved) break;
        }
        return edge;
    }

    private void PaintSurface(int barHeight, float scale, bool lightTaskbar)
    {
        RenderSurface(devices, barHeight, scale, lightTaskbar, hovered, (screenDc, memDc, _, width, height) =>
        {
            var size = new Size { W = width, H = height };
            var ptSrc = new Point { X = 0, Y = 0 };
            var blend = new BlendFunction { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            // Pass IntPtr.Zero for pptDst on WS_CHILD layered windows; SetWindowPos places it in client coords.
            if (UpdateLayeredWindow(hwnd, screenDc, IntPtr.Zero, ref size, memDc, ref ptSrc, 0, ref blend, UlwAlpha))
            {
                paintedW = width;
                paintedH = height;
                painted = true;
            }
        });
    }

    // The callback borrows the device contexts and premultiplied BGRA buffer for this call only.
    internal static void RenderSurface(Peripheral[] devices, int barHeight, float scale, bool lightTaskbar,
        bool hovered, Action<nint, nint, nint, int, int> present)
    {
        if (gdiplusToken == 0)
        {
            var input = new GdiplusStartupInput { Version = 1 };
            if (GdiplusStartup(out gdiplusToken, ref input, 0) != 0) return;
        }
        int paddingX = (int)Math.Round(8 * scale);
        int itemGap = (int)Math.Round(16 * scale);
        int[] widths = devices.Select(d => ItemWidthPx(d, scale)).ToArray();
        int width = Math.Max((int)Math.Round(48 * scale), paddingX * 2 + widths.Sum() + Math.Max(0, widths.Length - 1) * itemGap);
        int height = Math.Max(28, barHeight);

        var bmi = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        nint screenDc = GetDC(0);
        if (screenDc == 0) return;
        nint memDc = CreateCompatibleDC(screenDc);
        if (memDc == 0) { ReleaseDC(0, screenDc); return; }
        nint dib = CreateDIBSection(memDc, ref bmi, 0, out nint bits, 0, 0);
        if (dib == 0) { DeleteDC(memDc); ReleaseDC(0, screenDc); return; }
        nint oldBmp = SelectObject(memDc, dib);
        try
        {
            if (GdipCreateFromHDC(memDc, out nint g) == 0 && g != 0)
            {
                try
                {
                    GdipSetSmoothingMode(g, 4); // AntiAlias
                    GdipSetPixelOffsetMode(g, 4); // Half-pixel centers align strokes to pixel edges
                    GdipSetTextRenderingHint(g, 3); // AntiAliasGridFit
                    // Alpha=1/255 nearly-transparent clear so hover and clicks hit reliably across the full strip.
                    GdipGraphicsClear(g, 0x01000000u);

                    if (hovered)
                    {
                        uint pillBg = lightTaskbar ? 0x14000000u : 0x1AFFFFFFu;
                        float inset = 4 * scale;
                        FillRoundedRect(g, 0, inset, width - 1, Math.Max(4, height - inset * 2), 4 * scale, pillBg);
                    }

                    uint normalFg = lightTaskbar ? 0xFF1A1A1Au : 0xFFF3F3F3u;
                    uint asleepFg = lightTaskbar ? 0x8C525252u : 0x8C9CA3AFu;
                    uint chargingGreen = lightTaskbar ? 0xFF087B37u : 0xFF86EFACu;
                    uint lowRed = lightTaskbar ? 0xFFC42B1Cu : 0xFFF87171u;

                    GdipCreateFontFamilyFromName("Segoe Fluent Icons", 0, out nint iconFam);
                    if (iconFam == 0) GdipCreateFontFamilyFromName("Segoe MDL2 Assets", 0, out iconFam);
                    GdipCreateFontFamilyFromName("Segoe UI Variable Text", 0, out nint textFam);
                    if (textFam == 0) GdipCreateFontFamilyFromName("Segoe UI", 0, out textFam);

                    GdipCreateFont(iconFam, 16f * scale, 0, 2 /* UnitPixel */, out nint iconFont);
                    GdipCreateFont(textFam, 12.5f * scale, 0, 2, out nint textFont);
                    GdipCreateFont(textFam, 8.5f * scale, 1 /* Bold */, 2, out nint zSmallFont);
                    GdipCreateFont(textFam, 10.5f * scale, 1 /* Bold */, 2, out nint zBigFont);
                    GdipCreateStringFormat(0x1000 /* NoWrap */, 0, out nint fmt);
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

                            DrawDevice(g, dev.Kind, fg, slotX, height, scale, iconFont, fmt);
                            float statusX = slotX + MathF.Round((IconWidth(dev.Kind) + 5) * scale);

                            if (asleep)
                            {
                                DrawText(g, "z", zSmallFont, asleepFg, statusX - scale, 3 * scale, 12 * scale, height * 0.65f, fmt);
                                DrawText(g, "Z", zBigFont, asleepFg, statusX + 5 * scale, 0, 14 * scale, height * 0.65f, fmt);
                                DrawText(g, "z", zSmallFont, asleepFg, statusX + 12 * scale, 3 * scale, 12 * scale, height * 0.65f, fmt);
                            }
                            else
                            {
                                if (charging)
                                {
                                    DrawChargingBolt(g, statusX, height / 2f, chargingGreen, scale);
                                    statusX += 12 * scale;
                                }
                                DrawText(g, $"{pct}%", textFont, fg, statusX - 2 * scale, 0, 44 * scale, height, fmt);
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

            present(screenDc, memDc, bits, width, height);
        }
        finally
        {
            SelectObject(memDc, oldBmp);
            DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    // Device silhouettes use physical pixel edges at 100%, scaled once for the taskbar DPI.
    private static int IconWidth(string kind) =>
        kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase) ? 11 : 16;

    private static void DrawDevice(nint g, string kind, uint fg, float x, int height, float scale,
        nint fallbackFont, nint fmt)
    {
        float pen = 1.15f * scale;
        float inset = pen / 2;
        float width = MathF.Round(IconWidth(kind) * scale);
        if (kind.Equals("Keyboard", StringComparison.OrdinalIgnoreCase))
        {
            float h = MathF.Round(11 * scale);
            float y = MathF.Floor((height - h) / 2);
            StrokeRoundedRect(g, x + inset, y + inset, width - pen, h - pen, 1.35f * scale, fg, pen);
            for (int row = 0; row < 2; row++)
            {
                for (int key = 0; key < 5; key++)
                {
                    float cx = x + width / 2 + (key - 2) * 2.45f * scale;
                    float cy = y + (3.15f + row * 2.25f) * scale;
                    FillRoundedRect(g, cx - .68f * scale, cy - .56f * scale, 1.36f * scale, 1.12f * scale, .26f * scale, fg);
                }
            }
            FillRoundedRect(g, x + width / 2 - 3.6f * scale, y + h - 3.5f * scale,
                7.2f * scale, 1.1f * scale, .45f * scale, fg);
        }
        else if (kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase))
        {
            float h = MathF.Round(16 * scale);
            float y = MathF.Floor((height - h) / 2);
            StrokeRoundedRect(g, x + inset, y + inset, width - pen, h - pen, 4.55f * scale, fg, pen);
            FillRoundedRect(g, x + (width - pen) / 2, y + inset, pen, 6.3f * scale, inset, fg);
        }
        else
        {
            var glyph = kind.ToLowerInvariant() switch
            {
                "headset" or "headphones" or "earbuds" => "\uE7F6",
                _ => "\uE702"
            };
            DrawText(g, glyph, fallbackFont, fg, x - 2 * scale, 0, 22 * scale, height, fmt);
        }
    }

    private static int ItemWidthPx(Peripheral dev, float scale)
    {
        int stateWidth;
        if (dev.State == BatteryState.Asleep) stateWidth = 20;
        else
        {
            int percent = dev.Levels.Min(l => l.Percent);
            stateWidth = percent == 100 ? 32 : percent < 10 ? 18 : 25;
            if (dev.Levels.Any(l => l.Charging)) stateWidth += 12;
        }
        return (int)Math.Round((IconWidth(dev.Kind) + 5 + stateWidth) * scale);
    }

    private static void DrawChargingBolt(nint g, float x, float cy, uint color, float scale)
    {
        PointF Point(float dx, float dy) => new(x + dx * scale, cy + dy * scale);
        PointF[] bolt = [Point(6, -7), Point(0, 1), Point(3.5f, 1),
                         Point(2, 7), Point(8, -1), Point(4.5f, -1)];
        if (GdipCreateSolidFill(color, out nint brush) == 0 && brush != 0)
        {
            GdipFillPolygon(g, brush, bolt, bolt.Length, 0);
            GdipDeleteBrush(brush);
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

    /// <summary>
    /// Detects whether the Windows taskbar surface is light, including when "Show accent color on taskbar" is enabled.
    /// </summary>
    private static bool IsLightTaskbar()
    {
        try
        {
            using var p = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (p?.GetValue("ColorPrevalence") is int cp && cp == 1)
            {
                using var dwm = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
                if (dwm?.GetValue("AccentColor") is int abgr)
                {
                    int r = abgr & 0xFF, g = (abgr >> 8) & 0xFF, b = (abgr >> 16) & 0xFF;
                    return 0.299 * r + 0.587 * g + 0.114 * b > 150;
                }
            }
            return p?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    private static bool IsTaskbarShown(nint tb) => ((ulong)GetWindowLongPtrW(tb, GwlStyle) & WsVisible) != 0;
    private static bool IsOwnVisible(nint w) => ((ulong)GetWindowLongPtrW(w, GwlStyle) & WsVisible) != 0;

    private static bool CoveredByVisibleSibling(nint w)
    {
        for (nint s = GetWindow(w, GwHwndPrev); s != 0; s = GetWindow(s, GwHwndPrev))
            if (IsWindowVisible(s)) return true;
        return false;
    }

    private void HideStrip()
    {
        if (hwnd != 0 && IsWindow(hwnd)) ShowWindow(hwnd, SwHide);
    }

    private void DestroyStripWindow()
    {
        if (hwnd != 0)
        {
            if (IsWindow(hwnd)) DestroyWindow(hwnd);
            hwnd = 0;
        }
        taskbar = 0;
        painted = false;
        hovered = false;
        trackingLeave = false;
    }

    private static nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == WmCreate)
        {
            var cs = Marshal.PtrToStructure<CreateStruct>(lParam);
            SetWindowLongPtrW(hwnd, GwlpUserData, cs.CreateParams);
            return 0;
        }
        nint ptr = GetWindowLongPtrW(hwnd, GwlpUserData);
        if (ptr != 0)
        {
            var self = GCHandle.FromIntPtr(ptr).Target as TaskbarBatteryStrip;
            if (self != null && !self.disposed)
            {
                switch (msg)
                {
                    case WmDisplayChange:
                        self.dispatcher.TryEnqueue(() => self.SyncStrip(forceRepaint: true));
                        return 0;
                    case WmMouseMove:
                        if (!self.hovered)
                        {
                            self.hovered = true;
                            self.SyncStrip(forceRepaint: true);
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
                        self.SyncStrip(forceRepaint: true);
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
        watchdog.Stop();
        DestroyStripWindow();
        if (selfHandle.IsAllocated) selfHandle.Free();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int W, H; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect : IEquatable<Rect>
    {
        public int Left, Top, Right, Bottom;
        public bool Equals(Rect o) => Left == o.Left && Top == o.Top && Right == o.Right && Bottom == o.Bottom;
        public override bool Equals(object? obj) => obj is Rect o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
        public static bool operator ==(Rect a, Rect b) => a.Equals(b);
        public static bool operator !=(Rect a, Rect b) => !a.Equals(b);
    }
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
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32.dll")] private static extern nint LoadCursorW(nint inst, nint name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string? cls, string? name);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern nint GetTopWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint hwnd, ref Point pt);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, IntPtr pptDst, ref Size psize, nint hdcSrc, ref Point pptSrc, uint crKey, ref BlendFunction pblend, uint flags);
    [DllImport("user32.dll", EntryPoint = "TrackMouseEvent")] private static extern bool TrackMouseEventNative(ref TrackMouseEvent tme);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint hwnd, int idx, nint val);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd, int idx);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader bmi, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdiplus.dll")] private static extern int GdiplusStartup(out nint token, ref GdiplusStartupInput input, nint output);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateFromHDC(nint hdc, out nint graphics);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteGraphics(nint graphics);
    [DllImport("gdiplus.dll")] private static extern int GdipSetSmoothingMode(nint graphics, int mode);
    [DllImport("gdiplus.dll")] private static extern int GdipSetPixelOffsetMode(nint graphics, int mode);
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
}
