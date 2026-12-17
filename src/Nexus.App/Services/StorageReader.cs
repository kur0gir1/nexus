using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Nexus.App.Services;

public sealed record FolderResult(ulong Bytes, long Files, long Skipped, long Links, string[] Largest);
public sealed record CleanupPreview(string[] Files, ulong Bytes, int Skipped);

public static class StorageReader
{
    // WMI reports volume repair status, not SMART or physical disk life.
    // Keep COM work on one worker. Never queue overlapping calls on repeated navigation.
    private static Task<Dictionary<char, string>>? _query;
    private static readonly Lock Gate = new();

    public static Task<Dictionary<char, string>> HealthAsync(CancellationToken token)
    {
        lock (Gate)
        {
            if (_query is not { IsCompleted: false }) _query = Task.Run(ReadHealth);
            return _query.WaitAsync(TimeSpan.FromSeconds(8), token);
        }
    }

    private static Dictionary<char, string> ReadHealth()
    {
        var health = new Dictionary<char, string>();
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!;
        dynamic locator = Activator.CreateInstance(type)!;
        dynamic storage = locator.ConnectServer(".", @"root\Microsoft\Windows\Storage");
        dynamic volumes = storage.ExecQuery("SELECT DriveLetter, HealthStatus FROM MSFT_Volume");
        int count = Math.Min((int)volumes.Count, 128);
        for (int i = 0; i < count; i++)
        {
            dynamic properties = volumes.ItemIndex(i).Properties_;
            object letter = properties.Item("DriveLetter").Value;
            object status = properties.Item("HealthStatus").Value;
            if (letter is null or DBNull || status is null or DBNull) continue;
            char key = char.ToUpperInvariant(Convert.ToChar(letter));
            if (char.IsAsciiLetter(key)) health[key] = HealthLabel(Convert.ToInt32(status));
        }
        return health;
    }

    public static string HealthLabel(int code) => code switch
    {
        0 => "Healthy",
        1 => "Scan needed",
        2 => "Spot fix needed",
        3 => "Full repair needed",
        _ => "Unknown"
    };

    public static Task<FolderResult> AnalyzeAsync(string path, CancellationToken token,
        IProgress<FolderResult>? progress = null) => Task.Run(() =>
    {
        var root = new DirectoryInfo(path);
        var timer = Stopwatch.StartNew();
        var largest = new PriorityQueue<string, long>();
        long files = 0, skipped = 0, links = 0;
        ulong bytes = 0;

        // Depth-first enumeration bounds both outstanding directory handles and file metadata.
        // Reject a selected path under a junction too. Do not open or hydrate files.
        for (var cursor = root; cursor != null; cursor = cursor.Parent)
        {
            token.ThrowIfCancellationRequested();
            if ((File.GetAttributes(cursor.FullName) & FileAttributes.ReparsePoint) != 0)
                throw new NotSupportedException("Choose a folder outside symbolic links or junctions.");
        }
        Visit(root, 0);
        return new FolderResult(bytes, files, skipped, links, largest.UnorderedItems
            .OrderByDescending(x => x.Priority).Select(x => x.Element).ToArray());

        void Visit(DirectoryInfo folder, int depth)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (depth >= 128) { skipped++; return; }
                if ((File.GetAttributes(folder.FullName) & FileAttributes.ReparsePoint) != 0)
                {
                    links++;
                    return;
                }
                foreach (var item in folder.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if (timer.ElapsedMilliseconds >= 250)
                    {
                        progress?.Report(new(bytes, files, skipped, links, []));
                        timer.Restart();
                    }
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) { links++; continue; }
                    if (item is DirectoryInfo child) Visit(child, depth + 1);
                    else if (item is FileInfo file)
                    {
                        try
                        {
                            long length = file.Length;
                            bytes = checked(bytes + (ulong)length);
                            files++;
                            if (largest.Count < 5 || (largest.TryPeek(out _, out long smallest) && length > smallest))
                            {
                                largest.Enqueue($"{length:N0} B  ·  {Path.GetRelativePath(root.FullName, file.FullName)}", length);
                                if (largest.Count > 5) largest.Dequeue();
                            }
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
                    }
                }
            }
            catch (Exception e) when (depth > 0 && e is IOException or UnauthorizedAccessException) { skipped++; }
        }
    }, token);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        public int Aborted;
        public IntPtr NameMappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOp op);

    public static Task<CleanupPreview> PreviewCleanupAsync(string? directory, TimeSpan minAge, CancellationToken token) => Task.Run(() =>
    {
        string target = string.IsNullOrWhiteSpace(directory) ? Path.GetTempPath() : directory;
        var root = new DirectoryInfo(target);
        if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0)
            return new CleanupPreview([], 0, 0);
        var cutoff = DateTimeOffset.UtcNow - minAge;
        var files = new List<string>();
        ulong bytes = 0;
        int skipped = 0;
        foreach (var file in root.EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false }))
        {
            token.ThrowIfCancellationRequested();
            if (files.Count >= 500) break;
            try
            {
                if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) { skipped++; continue; }
                if (file.LastWriteTimeUtc > cutoff.UtcDateTime) { skipped++; continue; }
                bytes += (ulong)Math.Max(0, file.Length);
                files.Add(file.FullName);
            }
            catch { skipped++; }
        }
        return new CleanupPreview(files.ToArray(), bytes, skipped);
    }, token);

    public static Task<(int Recycled, int Skipped, ulong Bytes)> RecycleFilesAsync(IEnumerable<string> paths, CancellationToken token) => Task.Run(() =>
    {
        int recycled = 0, skipped = 0;
        ulong bytes = 0;
        foreach (var file in paths)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) { skipped++; continue; }
                ulong len = (ulong)Math.Max(0, info.Length);
                var op = new ShFileOp
                {
                    Func = 0x0003, // FO_DELETE
                    From = info.FullName + "\0\0",
                    Flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 // FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
                };
                if (SHFileOperation(ref op) == 0 && op.Aborted == 0 && !File.Exists(info.FullName))
                {
                    recycled++;
                    bytes += len;
                }
                else skipped++;
            }
            catch { skipped++; }
        }
        AppLog.Current.Write("Storage", $"Moved {recycled} temp file(s) to Recycle Bin ({bytes} bytes), {skipped} skipped");
        return (recycled, skipped, bytes);
    }, token);
}
