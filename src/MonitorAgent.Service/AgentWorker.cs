using MonitorAgent.Service.Modules;
using MonitorAgent.Shared.Storage;

namespace MonitorAgent.Service;

public class AgentWorker : BackgroundService
{
    private readonly AgentStateManager _state;
    private readonly ServerSyncClient _syncClient;
    private readonly NamedPipeIpcServer _ipcServer;
    private readonly WebHistoryCollector _webCollector;
    private readonly ILogger<AgentWorker> _logger;

    public AgentWorker(
        AgentStateManager state,
        ServerSyncClient syncClient,
        NamedPipeIpcServer ipcServer,
        WebHistoryCollector webCollector,
        ILogger<AgentWorker> logger)
    {
        _state = state;
        _syncClient = syncClient;
        _ipcServer = ipcServer;
        _webCollector = webCollector;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("TLA MonitorAgent Service starting...");
        _state.SyncFirewallNow();

        var ipcTask = _ipcServer.RunAsync(stoppingToken);
        var mainLoopTask = RunPeriodicLoopsAsync(stoppingToken);

        await Task.WhenAll(ipcTask, mainLoopTask);
    }

    private async Task RunPeriodicLoopsAsync(CancellationToken stoppingToken)
    {
        int tick = 0;
        // Initial full sync on service boot
        await _syncClient.SendHeartbeatAsync(forceSync: true, ct: stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            tick++;

            try
            {
                // 1. Every 1s: Count active time & scan newly launched installer processes (ONLY when MonitoringEnabled)
                _state.TickOneSecond();

                var cfg = _state.GetConfigSnapshot();
                bool isMonitoringActive = cfg.IsPaired && cfg.Controls.MonitoringEnabled;

                if (isMonitoringActive)
                {
                    _state.InstallerGuard.ScanRunningProcessesForInstallers(
                        cfg.Controls.SoftwareInstallPolicy,
                        _state.GetTempAllowInstallUntilUtc(),
                        () => _ = Task.Run(() => _syncClient.FlushPendingLogsAsync(CancellationToken.None)));
                }

                // 2. Every 4s: Smart Heartbeat Delta Sync (always stays connected to receive Active/Inactive commands)
                if (tick % 4 == 0)
                {
                    SessionLauncher.EnsureUiRunningInActiveSession();
                    _state.SyncFirewallNow();
                    _ = _syncClient.SendHeartbeatAsync(forceSync: false, ct: stoppingToken);
                }

                // 3. Every 25s: Collect Browser Web History + DNS Incognito Cache (ONLY when MonitoringEnabled && WebHistoryEnabled)
                if (tick % 25 == 0 && isMonitoringActive && cfg.Controls.WebHistoryEnabled)
                {
                    _ = Task.Run(() => _webCollector.CollectAll(cfg.ServerUrl), stoppingToken);
                }

                // 4. Every 35s: Upload batched Web & Software logs
                if (tick % 35 == 0 && isMonitoringActive)
                {
                    _ = _syncClient.FlushPendingLogsAsync(stoppingToken);
                }

                // 5. Every 45s: Scan Registry Uninstall keys for newly installed/uninstalled software (ONLY when MonitoringEnabled)
                if (tick % 45 == 0 && isMonitoringActive)
                {
                    _ = Task.Run(() => _state.InstallerGuard.ScanInstalledSoftwareChanges(), stoppingToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Agent periodic tick error");
            }
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("TLA MonitorAgent Service stopping.");
        return base.StopAsync(cancellationToken);
    }
}
