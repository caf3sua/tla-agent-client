using System.Net.Http.Json;
using System.Text.Json;
using MonitorAgent.Shared;
using MonitorAgent.Shared.Models;

namespace MonitorAgent.Service.Modules;

public class ServerSyncClient
{
    private readonly HttpClient _http;
    private readonly AgentStateManager _state;
    private readonly ILogger<ServerSyncClient> _logger;

    public ServerSyncClient(AgentStateManager state, ILogger<ServerSyncClient> logger)
    {
        _state = state;
        _logger = logger;
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12),
        };
    }

    public async Task<(bool Ok, string? Error)> PairWithServerAsync(string serverUrl, string pairingCode, CancellationToken ct = default)
    {
        string cleanUrl = serverUrl.Trim().TrimEnd('/');
        try
        {
            var payload = new AgentPairApiRequest
            {
                PairingCode = pairingCode.Trim().ToUpperInvariant(),
                Hostname = Environment.MachineName,
                OsVersion = Environment.OSVersion.VersionString,
                AgentVersion = AgentPaths.AgentVersion,
            };

            var resp = await _http.PostAsJsonAsync($"{cleanUrl}/api/v1/agent/pair", payload, ct);
            if (!resp.IsSuccessStatusCode)
            {
                string body = await resp.Content.ReadAsStringAsync(ct);
                return (false, ExtractApiDetail(body) ?? $"Lỗi ghép nối (HTTP {(int)resp.StatusCode})");
            }

            var data = await resp.Content.ReadFromJsonAsync<AgentPairApiResponse>(cancellationToken: ct);
            if (data == null || string.IsNullOrEmpty(data.DeviceToken))
                return (false, "Phản hồi từ Server không hợp lệ");

            _state.UpdatePairingConfig(cleanUrl, data);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Không kết nối được tới Server ({cleanUrl}): {ex.Message}");
        }
    }

    public async Task SendHeartbeatAsync(bool forceSync = false, CancellationToken ct = default)
    {
        var cfg = _state.GetConfigSnapshot();
        if (!cfg.IsPaired)
            return;

        try
        {
            // 1. Flush any pending offline parent PIN overrides first so Server accepts local changes
            if (cfg.PendingOfflineMonitoringEnabled.HasValue ||
                cfg.PendingOfflineUnlockForce ||
                cfg.PendingOfflineUnblockNetwork ||
                cfg.PendingOfflineBonusMinutes > 0)
            {
                await TryFlushOfflineOverridesAsync(cfg, ct);
                cfg = _state.GetConfigSnapshot();
            }

            var tel = _state.GetHeartbeatTelemetry();
            var reqBody = new AgentHeartbeatApiRequest
            {
                PolicyVersion = cfg.PolicyVersion,
                ForceSync = forceSync,
                Date = tel.DateStr,
                ActiveSecondsToday = tel.ActiveSec,
                IdleSecondsToday = tel.IdleSec,
                IsMonitoringActive = tel.IsMonitoringActive,
                IsScreenLocked = tel.IsLocked,
                LockReason = tel.LockReason,
                IsNetworkBlocked = _state.Firewall.IsBlocked,
                CurrentUser = tel.CurrentUser,
                AgentVersion = AgentPaths.AgentVersion,
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{cfg.ServerUrl}/api/v1/agent/heartbeat")
            {
                Content = JsonContent.Create(reqBody),
            };
            req.Headers.Add("X-Device-Token", cfg.DeviceToken);

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                return;

            var hbResp = await resp.Content.ReadFromJsonAsync<AgentHeartbeatApiResponse>(cancellationToken: ct);
            if (hbResp != null)
            {
                _state.ApplyHeartbeatDelta(hbResp);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Heartbeat skipped (offline or server unreachable): {Msg}", ex.Message);
        }
    }

    private async Task TryFlushOfflineOverridesAsync(AgentConfig cfg, CancellationToken ct)
    {
        var tel = _state.GetHeartbeatTelemetry();
        int bonusToSend = cfg.PendingOfflineBonusDate == tel.DateStr ? cfg.PendingOfflineBonusMinutes : 0;

        var payload = new AgentLocalOverrideApiRequest
        {
            Date = tel.DateStr,
            SetMonitoringEnabled = cfg.PendingOfflineMonitoringEnabled,
            UnlockForceLock = cfg.PendingOfflineUnlockForce,
            UnblockNetwork = cfg.PendingOfflineUnblockNetwork,
            AddBonusMinutes = bonusToSend,
            Note = cfg.PendingOfflineNote,
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{cfg.ServerUrl}/api/v1/agent/local-override")
        {
            Content = JsonContent.Create(payload),
        };
        req.Headers.Add("X-Device-Token", cfg.DeviceToken);

        using var resp = await _http.SendAsync(req, ct);
        if (resp.IsSuccessStatusCode)
        {
            int newVersion = 0;
            try
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.TryGetProperty("policy_version", out var pv))
                    newVersion = pv.GetInt32();
            }
            catch { }

            _state.ClearPendingOfflineOverrides(newVersion);
            await SendHeartbeatAsync(forceSync: true, ct: ct);
        }
    }

    public async Task FlushPendingLogsAsync(CancellationToken ct = default)
    {
        var cfg = _state.GetConfigSnapshot();
        if (!cfg.IsPaired)
            return;

        try
        {
            var (webBatch, swBatch) = _state.Store.DequeueBatchPeek(maxWeb: 200, maxSw: 100);
            if (webBatch.Count == 0 && swBatch.Count == 0)
                return;

            var payload = new AgentLogBatchApiRequest
            {
                WebHistories = webBatch.Select(x => x.Item).ToList(),
                SoftwareEvents = swBatch.Select(x => x.Item).ToList(),
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{cfg.ServerUrl}/api/v1/agent/logs/batch")
            {
                Content = JsonContent.Create(payload),
            };
            req.Headers.Add("X-Device-Token", cfg.DeviceToken);

            using var resp = await _http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                _state.Store.RemoveUploadedLogs(webBatch.Select(x => x.RowId), swBatch.Select(x => x.RowId));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Log batch sync deferred: {Msg}", ex.Message);
        }
    }

    private static string? ExtractApiDetail(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("detail", out var detail))
                return detail.ToString();
        }
        catch { }
        return null;
    }
}
