using System.Runtime.InteropServices;

namespace Nexus.App.Services;

internal static class GameIcon
{
    public const int Size = 96;

    // Extract the first icon resource without executing the game. DrawIconEx
    // composites 32-bit icons onto a transparent top-down BGRA bitmap.
    public static byte[]? Read(string path)
    {
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !GameScanner.IsLocal(path)) return null;
        if (PrivateExtractIconsW(path, 0, Size, Size, out var icon, 0, 1, 0) != 1 || icon == 0) return null;
        nint dc = 0, bitmap = 0, old = 0;
        try
        {
            dc = CreateCompatibleDC(0);
            if (dc == 0) return null;
            var header = new BitmapHeader { Bytes = Marshal.SizeOf<BitmapHeader>(), Width = Size, Height = -Size, Planes = 1, Bits = 32 };
            bitmap = CreateDIBSection(dc, ref header, 0, out var pixels, 0, 0);
            if (bitmap == 0) return null;
            old = SelectObject(dc, bitmap);
            if (old == 0 || !DrawIconEx(dc, 0, 0, icon, Size, Size, 0, 0, 3)) return null;
            GdiFlush();
            byte[] result = new byte[Size * Size * 4];
            Marshal.Copy(pixels, result, 0, result.Length);
            for (int i = 3; i < result.Length; i += 4)
                if (result[i] > 0) return result;
            return null;
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            if (dc != 0) DeleteDC(dc);
            DestroyIcon(icon);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Bytes, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageBytes, X, Y, Used, Important;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PrivateExtractIconsW(string path, int index, int w, int h, out nint icon, nint ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
