using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexus.App.Models;
using Nexus.App.Services;

namespace Nexus.App.ViewModels;

public sealed record DeviceRow(Peripheral Device, string Battery, string LastSeen, BatteryLevel[] Readings, string Warning)
{
    public bool HistoryExpanded { get; set; }
    public IEnumerable<IGrouping<string, BatteryLevel>> Components => Readings.GroupBy(r => r.Component);
    public string History => Readings.Length == 0 ? "No readings saved" :
        string.Join(Environment.NewLine, Readings.TakeLast(12).Reverse().Select(r => r.Detail));
}

public sealed class DevicesViewModel : ObservableObject
{
    private const string StorageKey = "devices.v1";
    private readonly BluetoothProvider _bluetooth = new();
    private readonly UsbHidProvider _usb = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly SemaphoreSlim _writes = new(1);
    private Task? _polling;
    private Task? _refresh;
    private Task<Peripheral[]>? _pending;
    private Peripheral[] _devices = [];
    private int _errors;
    private Func<string, string, Task>? _write;
    public BatteryJournal Journal { get; private set; } = new();
    public event Action? Changed;
    public event Action<string>? LowBattery;

    public string Summary { get; private set; } = "Checking devices…";
    public string Status { get; private set; } = "Reading Bluetooth and 2.4 GHz USB devices…";
    public string StoreStatus { get; private set; } = "";
    public DeviceRow[] Rows { get; private set; } = [];
    public DeviceRow[] HidRows { get; private set; } = [];
    public DeviceRow[] BluetoothRows { get; private set; } = [];
    public string HidSummary => HidRows.Length == 0 ? "No 2.4 GHz or USB HID receivers detected." : $"{HidRows.Length} connected receiver(s)";
    public string BluetoothSummary => BluetoothRows.Length == 0 ? "No paired Bluetooth devices found." : $"{BluetoothRows.Length} paired device(s)";
    public bool Ready { get; private set; }
    public bool CanRefresh { get; private set; }

    public async Task StartAsync(Func<string, Task<string?>> read, Func<string, string, Task> write)
    {
        if (_write != null) return;
        _write = write;
        try
        {
            var json = await read(StorageKey);
            if (json != null)
            {
                var journal = JsonSerializer.Deserialize<BatteryJournal>(json) ?? new();
                journal.Prune(DateTimeOffset.UtcNow);
                Journal = journal;
            }
        }
        catch (Exception)
        {
            StoreStatus = "Could not load local history. Using session data only.";
            _write = null;
        }
        if (_shutdown.IsCancellationRequested) return;
        Ready = true;
        OnPropertyChanged(nameof(Ready));
        if (_write != null && Journal.Samples.Count == 0) await SaveAsync();
        _polling = PollAsync();
    }

    private async Task PollAsync()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                await RefreshAsync(false);
                await Task.Delay(TimeSpan.FromSeconds(60 << Math.Min(_errors, 3)), _shutdown.Token);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
    }

    public Task RefreshAsync(bool manual)
    {
        if (_shutdown.IsCancellationRequested || !Ready) return Task.CompletedTask;
        if (_refresh is { IsCompleted: false }) return _refresh;
        return _refresh = ReadAsync(manual);
    }

    private async Task ReadAsync(bool manual)
    {
        CanRefresh = false;
        OnPropertyChanged(nameof(CanRefresh));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        List<string> alerts = [];
        bool hadHistory = Journal.Samples.Count + Journal.Seen.Count + Journal.Latches.Count > 0;
        bool succeeded = false;
        Exception? bluetoothError = null;
        Exception? usbError = null;
        Peripheral[] btDevices = [];
        Peripheral[] usbDevices = [];
        try
        {
            // Some Windows GATT operations do not cancel immediately. Never queue another
            // read while one of them is still draining, even on repeated manual refreshes.
            if (_pending is { IsCompleted: false }) throw new TimeoutException();
            var usbTask = _usb.ReadAsync(timeout.Token);
            _pending = _bluetooth.ReadAsync(manual, timeout.Token);
            try { btDevices = await _pending.WaitAsync(timeout.Token); }
            catch (Exception ex) when (!_shutdown.IsCancellationRequested) { bluetoothError = ex; }
            try { usbDevices = await usbTask.WaitAsync(timeout.Token); }
            catch (Exception ex) when (!_shutdown.IsCancellationRequested) { usbError = ex; }

            if (bluetoothError != null && usbError != null) throw bluetoothError;
            _devices = btDevices.Concat(usbDevices)
                .OrderByDescending(x => x.Connected).ThenBy(x => x.Name).ToArray();
            var now = DateTimeOffset.UtcNow;
            alerts = Journal.Observe(_devices, now);
            Summary = Peripheral.Summary(_devices);
            string note = bluetoothError != null ? "  ·  Bluetooth unavailable"
                : usbError != null ? "  ·  USB HID unavailable" : "";
            Status = _devices.Length == 0
                ? $"No Bluetooth or 2.4 GHz USB devices found.{note}"
                : $"{_devices.Length} devices  ·  Checked {now.LocalDateTime:T}{note}";
            _errors = bluetoothError != null || usbError != null ? Math.Min(3, _errors + 1) : 0;
            succeeded = true;
        }
        catch (Exception error)
        {
            if (_shutdown.IsCancellationRequested) return;
            _errors = Math.Min(3, _errors + 1);
            _devices = _devices.Select(d => d with { Connected = null, State = BatteryState.Stale, Levels = [] }).ToArray();
            Summary = "Device status unavailable";
            Status = error switch
            {
                UnauthorizedAccessException => "Windows denied device access.",
                TimeoutException or OperationCanceledException => "Device check timed out. Try refreshing later.",
                _ => "Could not read devices. Check Bluetooth and USB in Windows Settings."
            };
        }
        if (_shutdown.IsCancellationRequested) return;
        CanRefresh = true;
        Publish();
        if (alerts.Count > 0) LowBattery?.Invoke(string.Join(" · ", alerts));
        if (succeeded && (_devices.Length > 0 || hadHistory))
            await SaveAsync();
    }

    private void Publish()
    {
        var expanded = Rows.Where(row => row.HistoryExpanded).Select(row => row.Device.Id).ToHashSet();
        Rows = _devices.Select(d =>
        {
            var seen = Journal.Seen.TryGetValue(d.Id, out var last)
                ? $"Last seen {last.LocalDateTime:g}" : "No connection recorded";
            bool low = d.Levels.Any(l => l.Percent <= Journal.Threshold);
            string badge = d.State == BatteryState.Asleep ? "Asleep"
                : d.Levels.Any(l => l.Charging) ? "Charging"
                : low ? "Low battery" : "";
            return new DeviceRow(d, Journal.BatteryText(d), seen, Journal.Readings(d.Id), badge)
                { HistoryExpanded = expanded.Contains(d.Id) };
        }).ToArray();
        HidRows = Rows.Where(r => r.Device.IsHid).ToArray();
        BluetoothRows = Rows.Where(r => !r.Device.IsHid).ToArray();
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HidRows));
        OnPropertyChanged(nameof(BluetoothRows));
        OnPropertyChanged(nameof(HidSummary));
        OnPropertyChanged(nameof(BluetoothSummary));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StoreStatus));
        OnPropertyChanged(nameof(CanRefresh));
        Changed?.Invoke();
    }

    public async Task ConfigureAsync(bool alerts, int threshold, int retention)
    {
        if (Journal.Alerts != alerts || Journal.Threshold != threshold) Journal.Latches.Clear();
        Journal.Alerts = alerts;
        Journal.Threshold = threshold;
        Journal.RetentionDays = retention;
        Journal.Prune(DateTimeOffset.UtcNow);
        Publish();
        await SaveAsync();
    }

    public async Task ClearHistoryAsync()
    {
        Journal.Clear();
        Publish();
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (_write == null) return;
        await _writes.WaitAsync();
        try
        {
            await _write(StorageKey, JsonSerializer.Serialize(Journal));
            StoreStatus = "";
        }
        catch (Exception) { StoreStatus = "Could not save device history or preferences."; }
        finally { _writes.Release(); }
        OnPropertyChanged(nameof(StoreStatus));
    }

    public async Task StopAsync()
    {
        _shutdown.Cancel();
        if (_polling != null) await _polling;
        if (_refresh != null) await _refresh;
        await _writes.WaitAsync();
        _writes.Release();
    }
}
