using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Nexus.App.Services;

public static class Diagnostics
{
    public static async Task<string> CheckAsync(string host, bool latency, CancellationToken token)
    {
        host = host.Trim();
        if (host.Length is 0 or > 253 || Uri.CheckHostName(host) == UriHostNameType.Unknown)
            return "Enter a single host name or IP address.";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            if (!latency && IPAddress.TryParse(host, out _)) return "Enter a host name to look up its addresses.";
            var targets = await Dns.GetHostAddressesAsync(host, deadline.Token);
            if (targets.Length == 0) return "No addresses found.";
            if (!latency) return string.Join(", ", targets.Select(a => a.ToString()));
            using var ping = new Ping();
            var response = await ping.SendPingAsync(targets[0], TimeSpan.FromSeconds(3), cancellationToken: deadline.Token);
            return response.Status == IPStatus.Success
                ? $"{response.RoundtripTime} ms round trip to {targets[0]}"
                : $"No reply ({response.Status}). This host may block ICMP.";
        }
        catch (OperationCanceledException) { return token.IsCancellationRequested ? "Cancelled" : "Request timed out."; }
        catch (SocketException) { return "DNS lookup failed. Check the host name and connection."; }
        catch (Exception ex) when (ex is PingException or ArgumentException or InvalidOperationException)
        { return "Couldn’t complete the request. Check the address and network permissions."; }
    }

    public static bool IsPrivateIpv4(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    public static async Task<string> DiscoverLocalAsync(CancellationToken token)
    {
        var local = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(IsPrivateIpv4);
        if (local == null) return "No active private IPv4 subnet detected.";

        var bytes = local.GetAddressBytes();
        string prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}";
        var found = new System.Collections.Concurrent.ConcurrentBag<(int Host, long Ms)>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        using var limit = new SemaphoreSlim(16);

        // Bounded opt-in probe of the local /24 gateway and first 64 addresses.
        var tasks = Enumerable.Range(1, 64).Select(async host =>
        {
            if (host == bytes[3]) return;
            await limit.WaitAsync(deadline.Token);
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync($"{prefix}.{host}", TimeSpan.FromMilliseconds(350), cancellationToken: deadline.Token);
                if (reply.Status == IPStatus.Success) found.Add((host, reply.RoundtripTime));
            }
            catch { /* Unreachable or timed out host */ }
            finally { limit.Release(); }
        });
        try { await Task.WhenAll(tasks); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return "Discovery cancelled."; }
        catch (OperationCanceledException) { /* Return partial results at 8s bound */ }

        var results = found.OrderBy(x => x.Host).Select(x => $"{prefix}.{x.Host} ({x.Ms} ms)").ToArray();
        AppLog.Current.Write("Network", $"Local discovery on {prefix}.0/24 found {results.Length} host(s)");
        return results.Length == 0
            ? $"No responsive hosts found in {prefix}.1–64 (local IP {local})."
            : $"Local IP {local}  ·  {results.Length} responsive host(s) in {prefix}.1–64:{Environment.NewLine}{string.Join(", ", results)}";
    }
}
