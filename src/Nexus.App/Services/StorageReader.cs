using System.Diagnostics;

namespace Nexus.App.Services;

public sealed record FolderResult(ulong Bytes, long Files, long Skipped, long Links, string[] Largest);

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
}
