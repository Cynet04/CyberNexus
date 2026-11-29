using CyberNexus.Agent;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection("Agent"));
builder.Services.AddSingleton<OsControl>();
builder.Services.AddHostedService<AgentWorker>();
await builder.Build().RunAsync();
