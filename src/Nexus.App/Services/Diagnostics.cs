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
}
