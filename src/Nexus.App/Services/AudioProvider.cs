using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Nexus.App.Services;

public record AudioEndpoint(string Id, string Name, bool IsInput, bool IsDefault, double? Volume, bool? Muted)
{
    public string Label => $"{(IsInput ? "Input" : "Output")}  ·  {Name}{(IsDefault ? "  ·  Default" : "")}";
    public string PresetKey => "eq." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Id)));
    public bool HasControls => Volume.HasValue && Muted.HasValue;
    public string Reading => HasControls ? $"{Volume:0}%  ·  {(Muted == true ? "Muted" : "Unmuted")}" : "Volume controls unavailable";
}

// COM vtable order follows mmdeviceapi.h, propsys.h and endpointvolume.h.
// All COM objects stay on the calling background thread and are released before return.
internal static class AudioProvider
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class Enumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, uint mask, out ICollection items);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(in Guid iid, uint context, nint parameters, out IVolume volume);
        void OpenPropertyStore(uint mode, out IProperties store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out uint state);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Value;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        void RegisterControlChangeNotify(nint client);
        void UnregisterControlChangeNotify(nint client);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float db, nint context);
        void SetMasterVolumeLevelScalar(float scalar, nint context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float scalar);
        void SetChannelVolumeLevel(uint channel, float db, nint context);
        void SetChannelVolumeLevelScalar(uint channel, float scalar, nint context);
        void GetChannelVolumeLevel(uint channel, out float db);
        void GetChannelVolumeLevelScalar(uint channel, out float scalar);
        void SetMute(int muted, nint context);
        void GetMute(out int muted);
    }

    private static string? FriendlyName(IDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        try
        {
            var key = new PropertyKey { Format = new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
            store.GetValue(key, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Value) : null; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static string? DefaultId(IDevices devices, int flow)
    {
        try
        {
            devices.GetDefaultAudioEndpoint(flow, 1, out var device); // eMultimedia
            try { device.GetId(out var id); return id; }
            finally { Marshal.ReleaseComObject(device); }
        }
        catch (COMException) { return null; }
    }

    private static (double? Volume, bool? Muted) ReadVolume(IDevice device)
    {
        device.Activate(typeof(IVolume).GUID, 23, 0, out var volume);
        try
        {
            volume.GetMasterVolumeLevelScalar(out var scalar);
            volume.GetMute(out var muted);
            return (scalar is >= 0 and <= 1 ? scalar * 100.0 : null, muted != 0);
        }
        finally { Marshal.ReleaseComObject(volume); }
    }

    public static (AudioEndpoint[], bool) Read(CancellationToken token)
    {
        var devices = (IDevices)new Enumerator();
        var endpoints = new List<AudioEndpoint>();
        bool incomplete = false;
        try
        {
            for (int flow = 0; flow <= 1; flow++)
            {
                token.ThrowIfCancellationRequested();
                var defaultId = DefaultId(devices, flow);
                ICollection collection;
                try { devices.EnumAudioEndpoints(flow, 1, out collection); }
                catch (COMException) { incomplete = true; continue; }
                try
                {
                    collection.GetCount(out var count);
                    for (uint i = 0; i < count; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        IDevice? device = null;
                        try
                        {
                            collection.Item(i, out device);
                            device.GetId(out var id);
                            string? name = null;
                            try { name = FriendlyName(device); }
                            catch (COMException) { incomplete = true; }
                            (double? level, bool? mute) = (null, null);
                            try { (level, mute) = ReadVolume(device); }
                            catch (COMException) { /* Endpoint may lack volume control. */ }
                            endpoints.Add(new(id, name ?? $"Endpoint {i + 1}", flow == 1, id == defaultId, level, mute));
                        }
                        catch (COMException) { incomplete = true; }
                        finally { if (device != null) Marshal.ReleaseComObject(device); }
                    }
                }
                finally { Marshal.ReleaseComObject(collection); }
            }
            return (endpoints.ToArray(), incomplete);
        }
        finally { Marshal.ReleaseComObject(devices); }
    }

    public static bool Apply(AudioEndpoint endpoint, double percent, bool muted)
    {
        if (!endpoint.HasControls || percent is not (>= 0 and <= 100)) return false;
        var devices = (IDevices)new Enumerator();
        try
        {
            devices.GetDevice(endpoint.Id, out var device);
            try
            {
                device.GetState(out uint state);
                if (state != 1) return false;
                var (current, isMuted) = ReadVolume(device);
                if (current != endpoint.Volume || isMuted != endpoint.Muted) return false;
                device.Activate(typeof(IVolume).GUID, 23, 0, out var control);
                try
                {
                    if (muted && isMuted != true) control.SetMute(1, 0);
                    if (Math.Round(current!.Value) != percent) control.SetMasterVolumeLevelScalar((float)(percent / 100), 0);
                    if (!muted && isMuted == true) control.SetMute(0, 0);
                }
                finally { Marshal.ReleaseComObject(control); }
                var (applied, finalMute) = ReadVolume(device);
                return applied.HasValue && Math.Abs(applied.Value - percent) <= 1 && finalMute == muted;
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }
}
