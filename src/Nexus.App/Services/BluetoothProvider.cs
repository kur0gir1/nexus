using System.Security.Cryptography;
using System.Text;
using Nexus.App.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace Nexus.App.Services;

public sealed class BluetoothProvider
{
    private const string Container = "System.Devices.Aep.ContainerId";
    private const string Connected = "System.Devices.Aep.IsConnected";
    private const string Category = "System.Devices.Aep.Category";
    private const string Life = "System.Devices.BatteryLife";

    // Enter on the UI context. Only initiation of FromIdAsync needs the UI thread.
    // Discovery, device property access and GATT transactions run on workers.
    public async Task<Peripheral[]> ReadAsync(bool manual, CancellationToken token)
    {
        var endpoints = await Task.Run(async () =>
        {
            var devices = new List<(string Id, bool Le, Peripheral Reading)>();
            foreach (var le in new[] { false, true })
            {
                string selector = le ? BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
                    : BluetoothDevice.GetDeviceSelectorFromPairingState(true);
                var matches = await DeviceInformation.FindAllAsync(selector,
                    new[] { Container, Connected, Category, Life }, DeviceInformationKind.AssociationEndpoint)
                    .AsTask(token);
                foreach (var endpoint in matches)
                    devices.Add((endpoint.Id, le, Describe(endpoint, le)));
            }
            return devices;
        }, token);

        var readings = new List<Peripheral>();
        foreach (var (id, le, reading) in endpoints)
        {
            token.ThrowIfCancellationRequested();
            readings.Add(le && reading.Connected == true
                ? await ReadBleAsync(reading, id, manual, token)
                : reading);
        }
        return readings.GroupBy(x => x.Id).Select(Peripheral.Combine)
            .OrderByDescending(x => x.Connected).ThenBy(x => x.Name).ToArray();
    }

    private static Peripheral Describe(DeviceInformation endpoint, bool le)
    {
        var properties = endpoint.Properties;
        properties.TryGetValue(Connected, out var connection);
        properties.TryGetValue(Container, out var container);
        properties.TryGetValue(Category, out var categories);
        properties.TryGetValue(Life, out var battery);
        string identity = container is Guid g && g != Guid.Empty ? g.ToString("D") : endpoint.Id;
        var key = "bt-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var kind = (categories as string[])?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        kind = kind?.Split('.').LastOrDefault(label => label is not ("Bluetooth" or "Wireless"));
        bool? connected = connection as bool?;
        BatteryLevel[] levels = connected == true && battery is byte value && BatteryLevel.Valid(value)
            ? [new("Battery", value, DateTimeOffset.UtcNow, "Windows property")] : [];
        var state = connected switch
        {
            false => BatteryState.Disconnected,
            null => BatteryState.UnknownConnection,
            true when levels.Length > 0 => BatteryState.Available,
            true => battery is null ? BatteryState.Unsupported : BatteryState.Error
        };
        return new Peripheral(key, string.IsNullOrWhiteSpace(endpoint.Name) ? "Unnamed device" : endpoint.Name,
            kind ?? "Peripheral", le ? "Bluetooth LE" : "Bluetooth", connected, state, levels);
    }

    private static async Task<Peripheral> ReadBleAsync(Peripheral fallback, string id, bool manual,
        CancellationToken token)
    {
        Peripheral Unavailable(BatteryState state) =>
            fallback.Levels.Length > 0 ? fallback : fallback with { State = state };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(9));
        try
        {
            var access = await Task.Run(() => DeviceAccessInformation.CreateFromId(id).CurrentStatus, timeout.Token);
            if (access is DeviceAccessStatus.DeniedBySystem or DeviceAccessStatus.DeniedByUser)
                return Unavailable(BatteryState.Denied);
            if (access != DeviceAccessStatus.Allowed && !manual)
                return Unavailable(BatteryState.NeedsAccess);

            timeout.Token.ThrowIfCancellationRequested();
            using var device = await BluetoothLEDevice.FromIdAsync(id).AsTask(timeout.Token).ConfigureAwait(false);
            if (device is null) return Unavailable(BatteryState.Error);
            if (device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return fallback with { Connected = false, State = BatteryState.Disconnected, Levels = [] };

            var result = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery).AsTask(timeout.Token);
            if (result.Status != GattCommunicationStatus.Success)
                return Unavailable(Failure(result.Status));

            var levels = new List<BatteryLevel>();
            var failure = BatteryState.Unsupported;
            try
            {
                foreach (var service in result.Services)
                {
                    var chars = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel)
                        .AsTask(timeout.Token);
                    if (chars.Status != GattCommunicationStatus.Success)
                    {
                        failure = Failure(chars.Status);
                        continue;
                    }
                    foreach (var characteristic in chars.Characteristics)
                    {
                        if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) continue;
                        var read = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                        if (read.Status != GattCommunicationStatus.Success || read.Value?.Length != 1)
                        {
                            failure = Failure(read.Status);
                            continue;
                        }
                        using var reader = DataReader.FromBuffer(read.Value);
                        int level = reader.ReadByte();
                        if (!BatteryLevel.Valid(level))
                        {
                            failure = BatteryState.Error;
                            continue;
                        }
                        var descriptor = characteristic.PresentationFormats.FirstOrDefault(x => x.Namespace == 1);
                        var label = ComponentName(descriptor?.Description, characteristic.UserDescription,
                            result.Services.Count, characteristic.AttributeHandle);
                        levels.Add(new(label, level, DateTimeOffset.UtcNow, "GATT"));
                    }
                }
            }
            finally
            {
                foreach (var service in result.Services) service.Dispose();
            }
            return levels.Count > 0 ? fallback with { Levels = levels.ToArray(), State = BatteryState.Available }
                : Unavailable(failure);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (UnauthorizedAccessException) { return Unavailable(BatteryState.Denied); }
        catch (Exception) { return Unavailable(BatteryState.Error); }
    }

    private static BatteryState Failure(GattCommunicationStatus status) =>
        status == GattCommunicationStatus.AccessDenied ? BatteryState.Denied : BatteryState.Error;

    // Bluetooth SIG GATT namespace descriptors. Never infer a charging case from ordering or "main".
    public static string ComponentName(ushort? descriptor, string? text, int services, ushort handle) =>
        descriptor switch
        {
            0x010D => "Left",
            0x010E => "Right",
            _ => text?.Trim().ToLowerInvariant() switch
            {
                "left" or "left earbud" => "Left",
                "right" or "right earbud" => "Right",
                "case" or "charging case" => "Case",
                _ => services == 1 ? "Battery" : $"Battery #{handle}"
            }
        };
}
