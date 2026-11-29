using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CyberNexus.Shared;

namespace CyberNexus.Server.Services;

public sealed record DiscoveredHost(string IpAddress, string MacAddress, string? HostName);

public sealed class NetworkScanner
{
    private const string ArpTable = "/proc/net/arp";

    public async Task<(List<DiscoveredHost> Hosts, string Note)> ScanAsync(CancellationToken ct)
    {
        var local = FindLocalAddress();
        if (local is null) return ([], "No active IPv4 network found on this machine.");
        if (!File.Exists(ArpTable)) return ([], "Discovery reads the Linux ARP table, which this OS does not expose.");

        var prefix = string.Join('.', local.GetAddressBytes().Take(3));
        using var gate = new SemaphoreSlim(64);
        await Task.WhenAll(Enumerable.Range(1, 254).Select(async last =>
        {
            await gate.WaitAsync(ct);
            try
            {
                using var ping = new Ping();
                await ping.SendAsync($"{prefix}.{last}", 600);
            }
            catch (Exception) { }
            finally { gate.Release(); }
        }));

        var found = new List<DiscoveredHost>();
        foreach (var line in (await File.ReadAllLinesAsync(ArpTable, ct)).Skip(1))
        {
            var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 4 || cols[2] == "0x0" || !cols[0].StartsWith(prefix + '.')) continue;
            if (!MacAddress.TryNormalize(cols[3], out var mac)) continue;
            found.Add(new DiscoveredHost(cols[0], mac, await ResolveNameAsync(cols[0])));
        }
        return (found.OrderBy(h => Version.Parse(h.IpAddress)).ToList(), $"Scanned {prefix}.1 to {prefix}.254");
    }

    private static IPAddress? FindLocalAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(u => u.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    private static async Task<string?> ResolveNameAsync(string ip)
    {
        try
        {
            var lookup = Dns.GetHostEntryAsync(ip);
            return await Task.WhenAny(lookup, Task.Delay(800)) == lookup ? (await lookup).HostName : null;
        }
        catch (Exception) { return null; }
    }
}
