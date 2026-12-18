using System.Runtime.InteropServices;
using Nexus.App.Models;
using Nexus.App.Services;

namespace Nexus.App.Tests;

public static class StripChecks
{
    // Capture the actual DIB sent to UpdateLayeredWindow, without attaching to Explorer.
    public static byte[] Render(float scale, bool light, bool charging, bool asleep, int percent)
    {
        Peripheral Device(string kind, bool sleeping, bool pluggedIn) =>
            new("hid-" + kind, kind, kind, "USB", !sleeping,
                sleeping ? BatteryState.Asleep : BatteryState.Available,
                sleeping ? [] : [new("Battery", percent, DateTimeOffset.UnixEpoch, "fixture", pluggedIn)]);
        byte[] pixels = [];
        TaskbarBatteryStrip.RenderSurface([Device("Keyboard", false, false), Device("Mouse", asleep, charging)],
            (int)(48 * scale), scale, light, false, (_, _, bits, width, height) =>
            {
                pixels = new byte[width * height * 4];
                Marshal.Copy(bits, pixels, 0, pixels.Length);
            });
        return pixels;
    }

    public static void Run()
    {
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
        foreach (bool light in new[] { false, true })
        {
            var normal = Render(scale, light, false, false, 69);
            int width = normal.Length / ((int)(48 * scale) * 4);
            if (Math.Abs(width - 119 * scale) > 3) throw new Exception($"Invalid strip width: {width}");
            bool Ink(int x, int y) => normal[(y * width + x) * 4 + 3] > 80;
            foreach (var (left, right) in new[] { (8, 24), (29, 54), (70, 81), (86, 111) })
            {
                int count = 0;
                for (int y = 0; y < 48 * scale; y++)
                for (int x = (int)(left * scale); x < right * scale; x++)
                    if (Ink(x, y)) count++;
                if (count < 24 * scale) throw new Exception($"Empty taskbar item at {left}, {scale}x");
            }
            if (Render(scale, light, true, false, 69).Length <= normal.Length ||
                Render(scale, light, false, false, 100).Length <= normal.Length ||
                Render(scale, light, false, true, 69).Length >= normal.Length)
                throw new Exception("Invalid charging, three-digit or sleeping layout");
        }
        Console.WriteLine("PASS taskbar device icons, percentages and state layouts at 100/125/150/200% in both themes");
    }
}
