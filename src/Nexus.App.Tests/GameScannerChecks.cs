using Nexus.App.Services;
using System.Text.Json;

namespace Nexus.App.Tests;

internal static class GameScannerChecks
{
    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("nexus-games-");
        string Local(string name) => Path.Combine(root.FullName, name);
        string Put(string name, string content = "")
        {
            string path = Local(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }
        try
        {
            var scanner = new GameScanner(CancellationToken.None);
            string steam = Put(@"Extra\steamapps\common\Crash Race\Game\Binaries\Win64\Race-Win64-Shipping.exe");
            Put(@"Extra\steamapps\common\Crash Race\Crash Race.exe");
            Put(@"Extra\steamapps\common\Crash Race\CrashReportClient.exe");
            Put(@"Extra\steamapps\appmanifest_444.acf", """
                "appid" "444" "name" "Crash Race" "installdir" "Crash Race" "StateFlags" "4"
                """);
            Put(@"Steam\steamapps\libraryfolders.vdf", $"\"path\" \"{Local("Extra").Replace(@"\", @"\\")}\"");
            string cover = Put(@"Steam\appcache\librarycache\444\hash\library_header.jpg");
            scanner.ScanSteam(Local("Steam"));
            scanner.ScanSteam(Local("Steam"));
            if (scanner.Results.Single() != new DiscoveredGame("Crash Race", "Steam", steam, cover))
                throw new Exception("Secondary Steam library, duplicate, artwork or game target.");
            string epic = Put(@"Epic\Sky\bin\sky.exe");
            Put(@"Epic\Sky\UnityCrashHandler64.exe");
            Put(@"Manifests\bad.item", "{");
            Put(@"Manifests\sky.item", JsonSerializer.Serialize(new { DisplayName = "Sky", InstallLocation = Local(@"Epic\Sky"), LaunchExecutable = @"bin\sky.exe" }));
            Put(@"Manifests\skip.item", JsonSerializer.Serialize(new { DisplayName = "Missing", InstallLocation = Local("Steam"), LaunchExecutable = @"..\bad.exe", bIsIncompleteInstall = true }));
            Put("bad.exe");
            scanner.ScanEpic(Local("Manifests"));
            string league = Put(@"Riot\League of Legends\Game\League of Legends.exe");
            string client = Put(@"Riot\League of Legends\LeagueClient.exe");
            Put(@"Riot\Riot Client\RiotClientServices.exe");
            scanner.ScanCollection(Local("Riot"), "Riot Games");
            if (scanner.Results.Single(g => g.ExecutablePath == league).Client?.Identity != TrackedGame.Key(client))
                throw new Exception("Legacy client artwork identity.");
            if (GameIcon.Read(client) != null || GameIcon.Read(Path.Combine(AppContext.BaseDirectory, "Nexus.App.exe"))
                is not { Length: GameIcon.Size * GameIcon.Size * 4 })
                throw new Exception("Executable icon extraction or missing icon fallback.");
            Put(@"Xbox\Orbit\Content\MicrosoftGame.config", """<Game><ExecutableList><Executable Name="bin\orbit64.exe" /></ExecutableList></Game>""");
            Put(@"Xbox\Orbit\Content\Orbit.exe");
            string xbox = Put(@"Xbox\Orbit\Content\bin\orbit64.exe");
            scanner.ScanCollection(Local("Xbox"), "Xbox");
            string local = Put(@"Games\Island\Island.exe");
            Put(@"Games\Other\uninstall.exe");
            scanner.ScanFolder(Local("Games"));
            scanner.ScanFolder(Local(@"Games\Island"));
            if (!scanner.Results.Select(g => g.ExecutablePath).SequenceEqual([steam, local, league, xbox, epic]))
                throw new Exception("Storefront, folder, helper filter or title ordering.");
            var registered = new TrackedGame { Name = Path.GetFileName(steam), Title = "Crash Race", Source = "Steam",
                Identity = TrackedGame.Key(steam), Milliseconds = 72000, PowerPlanId = "old-plan" };
            string json = JsonSerializer.Serialize(registered);
            var saved = JsonSerializer.Deserialize<TrackedGame>(json);
            if (json.Contains(root.Name) || saved?.Name != "Race-Win64-Shipping.exe" || saved.Title != "Crash Race" ||
                saved.Source != "Steam" || saved.Milliseconds != 72000 || saved.PowerPlanId != "old-plan")
                throw new Exception("Library metadata or privacy regression.");
            if (GameScanner.IsLocal(@"\\server\share\game.exe") || GameScanner.IsLocal(@"\\?\C:\Games"))
                throw new Exception("Remote and device paths must be rejected.");
            try
            {
                new GameScanner(new CancellationToken(true)).ScanFolder(Local("Games"));
                throw new Exception("Folder scan ignored cancellation.");
            }
            catch (OperationCanceledException) { }
        }
        finally { root.Delete(true); }
        Console.WriteLine("PASS game discovery and targeting");
        if (Environment.GetEnvironmentVariable("NEXUS_TEST_GAME_SCAN") == "1")
        {
            var games = GameScanner.ScanAsync(CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine($"Live scan: {games.Length} games, {games.Count(g => g.Artwork != null)} covers, " +
                string.Join(", ", games.GroupBy(g => g.Source).Select(group => $"{group.Key} {group.Count()}")));
        }
    }
}
