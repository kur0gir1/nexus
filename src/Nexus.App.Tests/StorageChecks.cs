using Nexus.App.Services;

namespace Nexus.App.Tests;

public static class StorageChecks
{
    public static async Task RunAsync()
    {
        if (StorageReader.HealthLabel(0) != "Healthy" || StorageReader.HealthLabel(9) != "Unknown")
            throw new InvalidOperationException("Unexpected volume health mapping.");

        var folder = Directory.CreateTempSubdirectory("nexus-test-");
        var sub = folder.CreateSubdirectory("nested");
        string first = Path.Combine(folder.FullName, "first.bin");
        string second = Path.Combine(sub.FullName, "second.bin");
        try
        {
            await File.WriteAllBytesAsync(first, [1, 2, 3]);
            await File.WriteAllBytesAsync(second, [1, 2, 3, 4]);
            var result = await StorageReader.AnalyzeAsync(folder.FullName, CancellationToken.None);
            if (result is not { Bytes: 7, Files: 2, Links: 0, Skipped: 0 } ||
                result.Largest.Length != 2 || !result.Largest[0].EndsWith("second.bin"))
                throw new InvalidOperationException("Folder total or largest-file order mismatch.");
            try
            {
                await StorageReader.AnalyzeAsync(folder.FullName, new CancellationToken(true));
                throw new InvalidOperationException("Folder cancellation was ignored.");
            }
            catch (OperationCanceledException) { }
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
            sub.Delete();
            folder.Delete();
        }
    }
}
