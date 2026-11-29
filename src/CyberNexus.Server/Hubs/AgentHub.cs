using System.Security.Cryptography;
using System.Text;
using CyberNexus.Server.Data;
using CyberNexus.Server.Services;
using CyberNexus.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CyberNexus.Server.Hubs;

public sealed class AgentHub(
    CyberNexusDb db,
    AgentRegistry registry,
    Dispatcher dispatcher,
    IHubContext<DashboardHub> dashboard,
    IConfiguration config,
    ILogger<AgentHub> log) : Hub
{
    public async Task<RegistrationResult> Register(AgentHello hello)
    {
        var expected = Encoding.UTF8.GetBytes(config["Agents:Token"] ?? "");
        var supplied = Encoding.UTF8.GetBytes(hello.Token ?? "");
        if (expected.Length == 0 || expected.Length != supplied.Length || !CryptographicOperations.FixedTimeEquals(expected, supplied))
        {
            log.LogWarning("Agent {Mac} rejected: bad token", hello.MacAddress);
            return new RegistrationResult(false, "Bad agent token.");
        }
        if (!MacAddress.TryNormalize(hello.MacAddress, out var mac))
            return new RegistrationResult(false, "Invalid MAC address.");

        var computer = await db.Computers.FirstOrDefaultAsync(c => c.MacAddress == mac);
        if (computer is null)
        {
            log.LogWarning("Unregistered machine {Mac} ({Host}) tried to connect", mac, hello.HostName);
            return new RegistrationResult(false, $"MAC {mac} is not registered. Add it in the dashboard first.");
        }

        computer.HostName = hello.HostName;
        computer.LastIp = hello.IpAddress;
        computer.OperatingSystem = hello.OperatingSystem;
        computer.LastSeenAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        registry.Connect(mac, new AgentInfo(Context.ConnectionId, hello.HostName, hello.IpAddress, hello.OperatingSystem));
        await dispatcher.SyncAsync(computer);
        await dispatcher.NotifyFloorChangedAsync();
        return new RegistrationResult(true, computer.Name);
    }

    public Task Heartbeat(Heartbeat beat)
    {
        if (registry.MacFor(Context.ConnectionId) is { } mac && registry.Get(mac) is { } agent)
        {
            agent.LastHeartbeat = DateTime.UtcNow;
            agent.UptimeMinutes = beat.UptimeMinutes;
            agent.OpenWindows = beat.OpenWindows ?? [];
        }
        return Task.CompletedTask;
    }

    public async Task ReportResult(CommandResult result)
    {
        if (registry.MacFor(Context.ConnectionId) is not { } mac) return;
        var name = await db.Computers.Where(c => c.MacAddress == mac).Select(c => c.Name).FirstOrDefaultAsync() ?? mac;
        await dashboard.Clients.All.SendAsync("commandResult", new { computer = name, command = result.Command, ok = result.Ok, message = result.Message });
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (registry.Disconnect(Context.ConnectionId) is not null)
            await dispatcher.NotifyFloorChangedAsync();
        await base.OnDisconnectedAsync(exception);
    }
}
