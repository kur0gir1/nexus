using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nexus.App.Interop;

public sealed record SystemSample(
    [property: JsonConverter(typeof(UnixMilliseconds))] DateTimeOffset ObservedAt,
    double? CpuPercent, ulong? TotalBytes, ulong? UsedBytes, ulong? UptimeSeconds,
    GpuSample[] Gpus, ProcessSample[] Processes, NetworkSample[] Networks,
    DriveSample[] Drives, PowerSample? Power, string[] Errors);

public sealed record GpuSample(string Name, double? UsagePercent, ulong? UsedBytes, ulong? TotalBytes,
    ulong? SharedBytes, double? TemperatureC, string Provider);
public sealed record ProcessSample(uint Pid, string Name, double? CpuPercent, ulong? MemoryBytes);
public sealed record NetworkSample(string Name, string State, string[] Addresses,
    double? ReceiveBytesPerSecond, double? SendBytesPerSecond);
public sealed record DriveSample(string Mount, string Name, ulong TotalBytes, ulong FreeBytes);
public sealed record PowerSample(int? BatteryPercent, bool? OnAc, bool? Charging);

internal sealed class UnixMilliseconds : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.ToUnixTimeMilliseconds());
}

public sealed class NativeEngine : IDisposable
{
    private const string Library = "nexus_engine.dll";
    private const string Repair = "Rebuild or reinstall the matching x64 nexus_engine.dll beside NEXUS.";
    private readonly byte[] buffer = new byte[4 * 1024 * 1024];
    private readonly Lock gate = new();
    private int handle;

    public NativeEngine()
    {
        try
        {
            uint version = nexus_abi_version();
            if (version != 1)
                throw new InvalidOperationException($"Engine ABI {version} is incompatible with ABI 1. {Repair}");
            handle = nexus_create();
            if (handle <= 0)
                throw new InvalidOperationException($"Engine initialization failed ({handle}). Close other engine sessions and retry.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new InvalidOperationException($"Engine missing or incompatible. {Repair}", ex);
        }
    }

    public SystemSample Sample()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(handle == 0, this);
            int length = nexus_snapshot(handle, buffer, (uint)buffer.Length);
            if (length <= 0 || length > buffer.Length)
                throw new InvalidOperationException($"Engine sampling failed ({length}). Restart NEXUS.");
            return JsonSerializer.Deserialize<SystemSample>(buffer.AsSpan(0, length))
                ?? throw new InvalidDataException("Empty engine snapshot.");
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (handle == 0) return;
            nexus_destroy(handle);
            handle = 0;
        }
    }

    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern uint nexus_abi_version();
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int nexus_create();
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int nexus_snapshot(int handle, [Out] byte[] buffer, uint capacity);
    [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int nexus_destroy(int handle);
}
