using System.Collections.Concurrent;

namespace CyberNexus.Server.Services;

public sealed class AgentInfo(string connectionId, string hostName, string ipAddress, string operatingSystem)
{
    public string ConnectionId { get; } = connectionId;
    public string HostName { get; } = hostName;
    public string IpAddress { get; } = ipAddress;
    public string OperatingSystem { get; } = operatingSystem;
    public DateTime ConnectedAt { get; } = DateTime.UtcNow;
    public DateTime LastHeartbeat { get; set; } = DateTime.UtcNow;
    public int UptimeMinutes { get; set; }
    public string[] OpenWindows { get; set; } = [];
}

public sealed class AgentRegistry
{
    private readonly ConcurrentDictionary<string, AgentInfo> agentsByMac = new();
    private readonly ConcurrentDictionary<string, string> macByConnection = new();

    public void Connect(string mac, AgentInfo info)
    {
        if (agentsByMac.TryGetValue(mac, out var previous)) macByConnection.TryRemove(previous.ConnectionId, out _);
        agentsByMac[mac] = info;
        macByConnection[info.ConnectionId] = mac;
    }

    public string? Disconnect(string connectionId)
    {
        if (!macByConnection.TryRemove(connectionId, out var mac)) return null;
        if (agentsByMac.TryGetValue(mac, out var current) && current.ConnectionId == connectionId)
            agentsByMac.TryRemove(mac, out _);
        return mac;
    }

    public AgentInfo? Get(string mac) => agentsByMac.TryGetValue(mac, out var info) ? info : null;
    public string? MacFor(string connectionId) => macByConnection.TryGetValue(connectionId, out var mac) ? mac : null;
}
