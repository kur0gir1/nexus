using Nexus.App.Services;
using Nexus.App.Tests;
using Microsoft.UI.Xaml;

EngineChecks.Run();
Console.WriteLine("PASS engine lifecycle and sampling");
var folder = Directory.CreateTempSubdirectory("nexus-checks-");
try
{
    var path = Path.Combine(folder.FullName, "test.db");
    var store = new LocalStore(path);
    var first = new Preferences(store);
    await first.LoadAsync();
    if (first.RefreshSeconds != 1 || first.Theme != ElementTheme.Default) throw new Exception("Defaults");
    await first.UpdateAsync(ElementTheme.Dark, 5);
    await Task.WhenAll(Enumerable.Range(0, 8).Select(i => store.WriteAsync($"test'{i}", "✓")));
    var reopened = new Preferences(new LocalStore(path));
    await reopened.LoadAsync();
    if (reopened.Theme != ElementTheme.Dark || reopened.RefreshSeconds != 5 ||
        await store.ReadAsync("test'7") != "✓") throw new Exception("Persistence");
    await store.WriteAsync("appearance", """{"Theme":999,"RefreshSeconds":0}""");
    var invalid = new Preferences(store);
    await invalid.LoadAsync();
    if (invalid.RefreshSeconds != 1) throw new Exception("Invalid refresh preference");
    Console.WriteLine("PASS migration, defaults, concurrent writes, restart and invalid preferences");
}
finally { folder.Delete(true); }
await DeviceChecks.RunAsync();
Console.WriteLine("PASS Bluetooth state, history and alert policy");
await ControlChecks.RunAsync();
Console.WriteLine("PASS hardware controls");
await StorageChecks.RunAsync();
Console.WriteLine("PASS storage analysis");
RuleChecks.Run();
Console.WriteLine("PASS game and automation rules");
await DashboardChecks.RunAsync();
