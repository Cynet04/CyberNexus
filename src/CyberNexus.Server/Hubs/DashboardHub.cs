using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CyberNexus.Server.Hubs;

[Authorize]
public sealed class DashboardHub : Hub;
