using CyberNexus.Server.Data;
using CyberNexus.Server.Hubs;
using CyberNexus.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CyberNexus.Server.Services;

public sealed class Dispatcher(IHubContext<AgentHub> agents, IHubContext<DashboardHub> dashboard, AgentRegistry registry, CyberNexusDb db)
{
    public async Task<bool> SendAsync(Computer computer, CommandRequest command)
    {
        var agent = registry.Get(computer.MacAddress);
        if (agent is null) return false;
        await agents.Clients.Client(agent.ConnectionId).SendAsync("Execute", command);
        return true;
    }

    public async Task<RulesPayload> LoadRulesAsync()
    {
        var rules = await db.BlockRules.AsNoTracking().ToListAsync();
        return new RulesPayload(
            rules.Where(r => r.Kind == RuleKinds.Site).Select(r => r.Value).ToArray(),
            rules.Where(r => r.Kind == RuleKinds.App).Select(r => r.Value).ToArray());
    }

    public async Task SyncAsync(Computer computer)
    {
        await SendAsync(computer, new CommandRequest(computer.IsLocked ? Commands.Lock : Commands.Unlock));
        await SendAsync(computer, new CommandRequest(computer.InternetAllowed ? Commands.InternetOn : Commands.InternetOff));
        await SendAsync(computer, new CommandRequest(Commands.ApplyRules, Rules: await LoadRulesAsync()));
    }

    public async Task BroadcastRulesAsync()
    {
        var payload = new CommandRequest(Commands.ApplyRules, Rules: await LoadRulesAsync());
        foreach (var computer in await db.Computers.AsNoTracking().ToListAsync())
            await SendAsync(computer, payload);
    }

    public Task NotifyFloorChangedAsync() => dashboard.Clients.All.SendAsync("floorChanged");
}
