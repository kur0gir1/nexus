using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.App.Interop;
using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed record VolumeRow(string Title, string Capacity, string Health, bool HasCapacity, double Used);

public sealed class StorageViewModel : ObservableObject
{
    private Dictionary<char, string> _health = [];
    public VolumeRow[] Volumes { get; private set; } = [];
    public string HealthStatus { get; private set; } = "Reading volume health…";
    public string DriveStatus { get; private set; } = "Waiting for drives…";
    public string FolderStatus { get; private set; } = "Select a folder to count files and find its five largest files.";
    public string LargestFiles { get; private set; } = "";

    public void Refresh(Dashboard dashboard)
    {
        var drives = dashboard.Current?.Drives ?? [];
        var rows = drives.Select(Volume).ToArray();
        if (!Volumes.SequenceEqual(rows))
        {
            Volumes = rows;
            OnPropertyChanged(nameof(Volumes));
        }
        DriveStatus = drives.Length > 0 ? dashboard.Updated : dashboard.Problem ??
            (dashboard.Current == null ? "Waiting for drives…" : "No drive readings available.");
        OnPropertyChanged(nameof(DriveStatus));
    }

    private VolumeRow Volume(DriveSample drive)
    {
        var name = string.IsNullOrEmpty(drive.Name) ? drive.Mount : $"{drive.Name} ({drive.Mount})";
        string health = drive.Mount.Length >= 2 && drive.Mount[1] == ':' &&
            _health.TryGetValue(char.ToUpperInvariant(drive.Mount[0]), out var status) ? status : "Unavailable";
        bool valid = drive.TotalBytes > 0 && drive.FreeBytes <= drive.TotalBytes;
        return new(name, valid ? $"{Dashboard.Size(drive.FreeBytes)} free of {Dashboard.Size(drive.TotalBytes)}"
            : "Capacity unavailable", $"Volume health  ·  {health}", valid,
            valid ? 100d * (drive.TotalBytes - drive.FreeBytes) / drive.TotalBytes : 0);
    }

    public async Task LoadHealthAsync(CancellationToken token)
    {
        _health.Clear();
        HealthStatus = "Reading volume health…";
        OnPropertyChanged(nameof(HealthStatus));
        try
        {
            var result = await StorageReader.HealthAsync(token);
            if (token.IsCancellationRequested) return;
            _health = result;
            HealthStatus = result.Count > 0
                ? $"Windows volume health  ·  Checked {DateTime.Now:T}" : "Volume health unavailable";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception) { HealthStatus = "Windows volume health unavailable"; }
        OnPropertyChanged(nameof(HealthStatus));
    }

    public async Task AnalyzeAsync(string path, CancellationToken token)
    {
        LargestFiles = "";
        OnPropertyChanged(nameof(LargestFiles));
        SetFolderStatus("Counting files…");
        bool done = false;
        var progress = new Progress<FolderResult>(sample =>
        {
            if (!done && !token.IsCancellationRequested) SetFolderStatus($"Counting…  ·  {Details(sample)}");
        });
        try
        {
            var result = await StorageReader.AnalyzeAsync(path, token, progress);
            token.ThrowIfCancellationRequested();
            SetFolderStatus($"{path}{Environment.NewLine}{Details(result)}");
            if (result.Largest.Length > 0)
            {
                LargestFiles = "Largest files" + Environment.NewLine + string.Join(Environment.NewLine, result.Largest);
                OnPropertyChanged(nameof(LargestFiles));
            }
        }
        catch (OperationCanceledException) { SetFolderStatus("Analysis canceled."); }
        catch (NotSupportedException) { SetFolderStatus("Choose a folder outside symbolic links and junctions."); }
        catch (Exception) { SetFolderStatus("Could not read this folder. Check its location and permissions."); }
        finally { done = true; }
    }

    private static string Details(FolderResult result) =>
        $"{result.Files:N0} files  ·  {Dashboard.Size(result.Bytes)}  ·  {result.Links:N0} links skipped  ·  {result.Skipped:N0} inaccessible or too deep";

    public void SetFolderStatus(string message)
    {
        FolderStatus = message;
        OnPropertyChanged(nameof(FolderStatus));
    }
}
