using System.Text;

namespace Nexus.App.Services;

public sealed class AppLog(string path)
{
    public static AppLog Current { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nexus", "nexus.log"));

    private readonly SemaphoreSlim gate = new(1);
    private Task pending = Task.CompletedTask;

    public string FilePath => path;

    public void Write(string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string cleanCategory = Sanitize(category, 24);
        string cleanMessage = Sanitize(message, 400);
        string line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{cleanCategory}] {cleanMessage}{Environment.NewLine}";
        pending = WriteInternalAsync(line);
    }

    private async Task WriteInternalAsync(string line)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                File.AppendAllText(path, line, Encoding.UTF8);
            }).ConfigureAwait(false);
        }
        catch (Exception) { /* Never crash callers on log I/O failure. */ }
        finally { gate.Release(); }
    }

    public async Task FlushAsync()
    {
        try { await pending.ConfigureAwait(false); }
        catch (Exception) { }
    }

    public async Task<(string Text, int TotalLines, long SizeBytes)> ReadRecentAsync(int maxLines = 200)
    {
        await FlushAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (!File.Exists(path)) return ("No log entries recorded yet.", 0, 0L);
                var info = new FileInfo(path);
                var lines = File.ReadAllLines(path, Encoding.UTF8);
                var tail = lines.TakeLast(Math.Max(1, maxLines)).Reverse();
                return (lines.Length == 0 ? "No log entries recorded yet." : string.Join(Environment.NewLine, tail),
                    lines.Length, info.Length);
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<string> ReadAllAsync()
    {
        await FlushAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "").ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task ClearAsync()
    {
        await FlushAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                if (File.Exists(path)) File.Delete(path);
            }).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private static string Sanitize(string text, int maxLength)
    {
        var single = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return single.Length <= maxLength ? single : single[..maxLength] + "…";
    }
}
