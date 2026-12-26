using MonitorAgent.Service;
using MonitorAgent.Service.Modules;
using MonitorAgent.Shared.Storage;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "TlaMonitorService";
});

builder.Services.AddSingleton<LocalSqliteStore>();
builder.Services.AddSingleton<FirewallManager>();
builder.Services.AddSingleton<SoftwareAndInstallerGuard>();
builder.Services.AddSingleton<WebHistoryCollector>();
builder.Services.AddSingleton<AgentStateManager>();
builder.Services.AddSingleton<ServerSyncClient>();
builder.Services.AddSingleton<NamedPipeIpcServer>();
builder.Services.AddHostedService<AgentWorker>();

var host = builder.Build();
host.Run();
