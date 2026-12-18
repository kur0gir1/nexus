namespace Nexus.App.Services;

internal static class AppData
{
    // Never load a user's saved game profiles or automation rules in a UI test.
    internal static string Root { get; } = ResolveRoot();

    private static string ResolveRoot()
    {
        bool isolated = AppContext.TryGetSwitch("Nexus.IsolatedData", out bool enabled) && enabled;
        if (!isolated && !Environment.GetCommandLineArgs().Contains("--smoke-test"))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nexus");

        // LocalStore and AppLog create this directory on their background workers.
        string root = Path.Combine(Path.GetTempPath(), $"nexus-smoke-{Guid.NewGuid():N}");
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                foreach (string file in new[] { "nexus.db", "nexus.db-journal", "nexus.db-shm", "nexus.db-wal", "nexus.log" })
                    File.Delete(Path.Combine(root, file));
                Directory.Delete(root);
            }
            catch (IOException) { /* A missing or busy test directory must not block shutdown. */ }
            catch (UnauthorizedAccessException) { }
        };
        return root;
    }
}
