using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using CyberNexus.Shared;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Options;

namespace CyberNexus.Agent;

public sealed class AgentWorker(IOptions<AgentOptions> options, OsControl os, ILogger<AgentWorker> log) : BackgroundService
{
    private readonly AgentOptions config = options.Value;
    private HubConnection? hub;
    private volatile bool locked = true;
    private volatile string[] blockedApps = [];
    private string macAddress = "";
    private string ipAddress = "";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!Uri.TryCreate(config.ServerUrl, UriKind.Absolute, out var serverUrl))
            throw new InvalidOperationException("Agent:ServerUrl in appsettings.json is not a valid URL.");

        var (detectedMac, detectedIp) = DetectIdentity();
        macAddress = string.IsNullOrWhiteSpace(config.MacAddress) ? detectedMac : MacAddress.Normalize(config.MacAddress);
        ipAddress = detectedIp;
        log.LogInformation("Agent identity: MAC {Mac}, IP {Ip}", macAddress, ipAddress);

        hub = new HubConnectionBuilder()
            .WithUrl(new Uri(serverUrl, "/hubs/agent"))
            .WithAutomaticReconnect(new RetryEveryFiveSeconds())
            .Build();
        hub.On<CommandRequest>("Execute", command => { _ = Task.Run(() => HandleAsync(command)); });
        hub.Reconnected += _ => RegisterAsync();

        _ = Task.Run(() => EnforceAsync(stop), stop);

        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (hub.State == HubConnectionState.Disconnected)
                {
                    await hub.StartAsync(stop);
                    await RegisterAsync();
                }
                else if (hub.State == HubConnectionState.Connected)
                {
                    await hub.InvokeAsync("Heartbeat", new Heartbeat((int)(Environment.TickCount64 / 60_000), OpenWindowTitles()), stop);
                }
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("Server not reachable: {Reason}", ex.Message);
            }
            await Task.Delay(TimeSpan.FromSeconds(5), stop);
        }
    }

    private async Task RegisterAsync()
    {
        var hello = new AgentHello(macAddress, Environment.MachineName, RuntimeInformation.OSDescription, ipAddress, config.Token);
        var result = await hub!.InvokeAsync<RegistrationResult>("Register", hello);
        if (result.Accepted)
        {
            log.LogInformation("Registered with the admin server as {Name}", result.Message);
            return;
        }
        log.LogError("Server refused this computer: {Reason}", result.Message);
        await hub.StopAsync();
    }

    private async Task EnforceAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (locked) await os.TryLockAsync();
                var apps = blockedApps;
                if (apps.Length > 0) os.KillBlockedApps(apps);
                await Task.Delay(TimeSpan.FromSeconds(3), stop);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { log.LogWarning("Enforcement error: {Reason}", ex.Message); }
        }
    }

    private async Task HandleAsync(CommandRequest request)
    {
        CommandResult result;
        try
        {
            result = request.Name switch
            {
                Commands.Lock => await SetLockedAsync(true),
                Commands.Unlock => await SetLockedAsync(false),
                Commands.Restart or Commands.Shutdown => await os.PowerAsync(request.Name),
                Commands.InternetOn => await os.SetInternetAsync(true, null),
                Commands.InternetOff => await os.SetInternetAsync(false, await ResolveAdminAddressAsync()),
                Commands.ApplyRules => await ApplyRulesAsync(request.Rules),
                Commands.Install or Commands.Update => await os.PackageAsync(request.Name, request.Argument),
                _ => new CommandResult(request.Name, false, "Unknown command.")
            };
        }
        catch (Exception ex)
        {
            result = new CommandResult(request.Name, false, ex.Message);
        }

        log.LogInformation("{Command}: {Message}", result.Command, result.Message);
        var worthReporting = !result.Ok || request.Name is Commands.Restart or Commands.Shutdown or Commands.Install or Commands.Update;
        if (worthReporting && hub?.State == HubConnectionState.Connected)
        {
            try { await hub.InvokeAsync("ReportResult", result); }
            catch (Exception ex) { log.LogWarning("Could not report result: {Reason}", ex.Message); }
        }
    }

    private async Task<CommandResult> SetLockedAsync(bool shouldLock)
    {
        locked = shouldLock;
        if (!shouldLock) return new CommandResult(Commands.Unlock, true, "Unlocked.");
        var ok = await os.TryLockAsync();
        return new CommandResult(Commands.Lock, ok, ok ? "Locked." : "The operating system refused to lock the screen.");
    }

    private async Task<CommandResult> ApplyRulesAsync(RulesPayload? rules)
    {
        blockedApps = rules?.BlockedApps ?? [];
        return await os.ApplyHostsAsync(rules?.BlockedSites ?? []);
    }

    private async Task<IPAddress?> ResolveAdminAddressAsync()
    {
        var host = new Uri(config.ServerUrl).Host;
        var addresses = await Dns.GetHostAddressesAsync(host);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
    }

    private static string[] OpenWindowTitles()
    {
        var titles = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(process.MainWindowTitle)) titles.Add(process.MainWindowTitle.Trim());
            }
            catch (Exception) { }
            finally { process.Dispose(); }
        }
        return titles.Distinct().Take(6).ToArray();
    }

    private static (string Mac, string Ip) DetectIdentity()
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                        && n.GetPhysicalAddress().GetAddressBytes().Length == 6)
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .FirstOrDefault() ?? throw new InvalidOperationException("No active network adapter found.");

        var ip = nic.GetIPProperties().UnicastAddresses
            .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
        return (MacAddress.Normalize(nic.GetPhysicalAddress().ToString()), ip);
    }

    private sealed class RetryEveryFiveSeconds : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) => TimeSpan.FromSeconds(5);
    }
}
