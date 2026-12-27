using Microsoft.Win32;
using MonitorAgent.Shared;
using MonitorAgent.Shared.Models;
using MonitorAgent.Shared.Security;
using MonitorAgent.Shared.Storage;

namespace MonitorAgent.Service.Modules;

public class AgentStateManager
{
    private static readonly string[] WeekdayKeys = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };

    private readonly LocalSqliteStore _store;
    private readonly FirewallManager _firewall;
    private readonly SoftwareAndInstallerGuard _installerGuard;
    private readonly object _stateLock = new();

    private AgentConfig _config;
    private int _latestUserIdleSeconds;
    private string? _currentUsername;
    private DateTime _lastUiPingUtc = DateTime.MinValue;
    private DateTime? _tempAllowInstallUntilUtc;

    // Anti-brute-force PIN protection (5 failed attempts -> 5 minute cooldown)
    private int _failedPinAttempts;
    private DateTime _pinLockoutUntilUtc = DateTime.MinValue;

    private bool _lastTaskMgrDisabled;

    public LocalSqliteStore Store => _store;
    public FirewallManager Firewall => _firewall;
    public SoftwareAndInstallerGuard InstallerGuard => _installerGuard;

    public AgentStateManager(
        LocalSqliteStore store,
        FirewallManager firewall,
        SoftwareAndInstallerGuard installerGuard)
    {
        _store = store;
        _firewall = firewall;
        _installerGuard = installerGuard;
        _config = DpapiConfigStore.Load();
    }

    public AgentConfig GetConfigSnapshot()
    {
        lock (_stateLock)
        {
            return _config;
        }
    }

    public DateTime? GetTempAllowInstallUntilUtc()
    {
        lock (_stateLock)
        {
            return _tempAllowInstallUntilUtc;
        }
    }

    public void UpdatePairingConfig(string serverUrl, AgentPairApiResponse resp)
    {
        lock (_stateLock)
        {
            _config = new AgentConfig
            {
                ServerUrl = serverUrl.TrimEnd('/'),
                DeviceId = resp.DeviceId,
                DeviceToken = resp.DeviceToken,
                DeviceName = resp.DeviceName,
                FamilyId = resp.FamilyId,
                FamilyName = resp.FamilyName,
                PolicyVersion = resp.PolicyVersion,
                Controls = resp.Controls,
                TimePolicy = resp.TimePolicy,
                FamilySecurity = resp.FamilySecurity,
            };
            DpapiConfigStore.Save(_config);
        }
        SyncFirewallNow();
    }

    public void ApplyHeartbeatDelta(AgentHeartbeatApiResponse hb)
    {
        lock (_stateLock)
        {
            string todayStr = GetDeviceLocalNow(_config.TimePolicy).ToString("yyyy-MM-dd");
            _store.EnsureServerFloorUsage(todayStr, hb.TodayActiveSeconds, hb.MtdActiveSeconds);

            if (hb.Changed)
            {
                _config.PolicyVersion = hb.PolicyVersion;
                if (hb.Controls != null)
                    _config.Controls = hb.Controls;
                if (hb.TimePolicy != null)
                    _config.TimePolicy = hb.TimePolicy;
                if (hb.FamilySecurity != null && !string.IsNullOrEmpty(hb.FamilySecurity.MasterPinHash))
                    _config.FamilySecurity = hb.FamilySecurity;

                DpapiConfigStore.Save(_config);
            }
        }
        SyncFirewallNow();
    }

    public void ClearPendingOfflineOverrides(int newPolicyVersion)
    {
        lock (_stateLock)
        {
            _config.PendingOfflineMonitoringEnabled = null;
            _config.PendingOfflineBonusMinutes = 0;
            _config.PendingOfflineBonusDate = null;
            _config.PendingOfflineUnlockForce = false;
            _config.PendingOfflineUnblockNetwork = false;
            _config.PendingOfflineNote = null;
            if (newPolicyVersion > 0)
                _config.PolicyVersion = newPolicyVersion;
            DpapiConfigStore.Save(_config);
        }
    }

    public void RecordUiPing(int idleSeconds, string? username)
    {
        lock (_stateLock)
        {
            _latestUserIdleSeconds = Math.Max(0, idleSeconds);
            if (!string.IsNullOrWhiteSpace(username))
                _currentUsername = username;
            _lastUiPingUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Called every 1 second by Worker loop. Counts active vs idle seconds accurately.
    /// </summary>
    public void TickOneSecond()
    {
        bool shouldLock;
        bool isInactive = false;
        lock (_stateLock)
        {
            if (!_config.IsPaired)
                return;

            if (!_config.Controls.MonitoringEnabled)
            {
                isInactive = true;
                shouldLock = false;
            }
            else
            {
                DateTime localNow = GetDeviceLocalNow(_config.TimePolicy);
                string todayStr = localNow.ToString("yyyy-MM-dd");
                var (todayActive, _, _) = _store.GetUsage(todayStr);

                var eval = EvaluateLockAndRemaining(_config, localNow, todayActive);
                shouldLock = eval.ShouldLock;

                bool hasActiveSession = SessionLauncher.HasInteractiveUserSession(out _);
                bool uiAlive = (DateTime.UtcNow - _lastUiPingUtc).TotalSeconds <= 10;
                int idleSec = uiAlive ? _latestUserIdleSeconds : 0;

                if (hasActiveSession && !shouldLock)
                {
                    // Exclude idle > 5 minutes (300s)
                    if (idleSec < 300)
                    {
                        _store.AddUsageTick(todayStr, addActiveSec: 1, addIdleSec: 0);
                    }
                    else
                    {
                        _store.AddUsageTick(todayStr, addActiveSec: 0, addIdleSec: 1);
                    }
                }
            }
        }

        if (isInactive)
        {
            _installerGuard.ResumeAllOnInactive();
        }

        UpdateTaskManagerPolicy(shouldLock);
    }

    public void SyncFirewallNow()
    {
        AgentConfig cfg;
        lock (_stateLock)
        {
            cfg = _config;
        }
        bool shouldBlockNet = cfg.IsPaired && cfg.Controls.MonitoringEnabled && cfg.Controls.NetworkBlocked;
        _firewall.ApplyNetworkState(shouldBlockNet, cfg.ServerUrl);
    }

    // ---------------- PIN Verification & Brute-Force Guard ----------------

    public (bool Valid, int LockoutRemainingSeconds) VerifyMasterPin(string? pin, string context, Action requestImmediateLogFlush)
    {
        lock (_stateLock)
        {
            int lockoutSec = GetPinLockoutRemainingUnlocked();
            if (lockoutSec > 0)
                return (false, lockoutSec);

            bool valid = PinHasher.VerifyPin(pin, _config.FamilySecurity.MasterPinHash);
            if (valid)
            {
                _failedPinAttempts = 0;
                _pinLockoutUntilUtc = DateTime.MinValue;
                return (true, 0);
            }

            _failedPinAttempts++;
            if (_failedPinAttempts >= 5)
            {
                _pinLockoutUntilUtc = DateTime.UtcNow.AddMinutes(5);
                _failedPinAttempts = 0;
            }

            string eventType = context == "uninstall" ? "uninstall_attempt_blocked" : "offline_unlock_failed";
            _store.EnqueueSoftwareEvent(new SoftwareEventLogItem
            {
                EventUid = $"pinfail:{DateTime.UtcNow.Ticks}",
                Timestamp = DateTime.UtcNow,
                EventType = eventType,
                SoftwareName = context == "uninstall" ? "TLA Monitor Agent Uninstaller" : "Parent PIN Verification",
                Note = context == "uninstall"
                    ? "Phát hiện thao tác gỡ cài đặt Agent nhưng nhập sai Mã PIN Phụ huynh"
                    : $"Nhập sai Mã PIN Phụ huynh tại màn hình {context}",
            });

            requestImmediateLogFlush();
            return (false, GetPinLockoutRemainingUnlocked());
        }
    }

    public void ApplyLocalParentOverride(IpcRequest req)
    {
        var notes = new List<string>();
        lock (_stateLock)
        {
            string todayStr = GetDeviceLocalNow(_config.TimePolicy).ToString("yyyy-MM-dd");

            if (req.SetMonitoringEnabled.HasValue && req.SetMonitoringEnabled.Value != _config.Controls.MonitoringEnabled)
            {
                _config.Controls.MonitoringEnabled = req.SetMonitoringEnabled.Value;
                _config.PendingOfflineMonitoringEnabled = req.SetMonitoringEnabled.Value;
                if (!req.SetMonitoringEnabled.Value)
                {
                    _config.Controls.ForceLockScreen = false;
                    _config.Controls.NetworkBlocked = false;
                }
                notes.Add(req.SetMonitoringEnabled.Value ? "Bật lại giám sát (Active)" : "Tạm dừng giám sát (Inactive)");
            }

            if (req.UnlockForceLock && _config.Controls.ForceLockScreen)
            {
                _config.Controls.ForceLockScreen = false;
                _config.PendingOfflineUnlockForce = true;
                notes.Add("Mở khóa màn hình");
            }

            if (req.UnblockNetwork && _config.Controls.NetworkBlocked)
            {
                _config.Controls.NetworkBlocked = false;
                _config.PendingOfflineUnblockNetwork = true;
                notes.Add("Bật lại mạng Internet");
            }

            if (req.AddBonusMinutes > 0)
            {
                int existingOffline = _config.PendingOfflineBonusDate == todayStr ? _config.PendingOfflineBonusMinutes : 0;
                _config.PendingOfflineBonusDate = todayStr;
                _config.PendingOfflineBonusMinutes = existingOffline + req.AddBonusMinutes;
                notes.Add($"+{req.AddBonusMinutes} phút dùng hôm nay");
            }

            if (req.TempAllowInstall15Min)
            {
                _tempAllowInstallUntilUtc = DateTime.UtcNow.AddMinutes(15);
                notes.Add("Cho phép cài phần mềm trong 15 phút");
            }

            if (!string.IsNullOrWhiteSpace(req.NewServerUrl))
            {
                _config.ServerUrl = req.NewServerUrl.Trim().TrimEnd('/');
                notes.Add($"Đổi Server URL -> {_config.ServerUrl}");
            }

            string summary = notes.Count > 0
                ? $"Phụ huynh thao tác tại PC: {string.Join(", ", notes)}"
                : "Phụ huynh mở bảng điều khiển tại PC";

            _config.PendingOfflineNote = summary;
            DpapiConfigStore.Save(_config);
        }

        SyncFirewallNow();
    }

    public UiStateSnapshot BuildUiSnapshot()
    {
        lock (_stateLock)
        {
            DateTime localNow = GetDeviceLocalNow(_config.TimePolicy);
            string todayStr = localNow.ToString("yyyy-MM-dd");
            var (todayActive, _, mtdActive) = _config.IsPaired ? _store.GetUsage(todayStr) : (0, 0, 0);
            var eval = EvaluateLockAndRemaining(_config, localNow, todayActive);

            return new UiStateSnapshot
            {
                IsPaired = _config.IsPaired,
                IsMonitoringEnabled = _config.Controls.MonitoringEnabled,
                IsWebHistoryEnabled = _config.Controls.WebHistoryEnabled,
                IsTimeLimitEnabled = _config.Controls.TimeLimitEnabled,
                ServerUrl = _config.ServerUrl,
                DeviceName = _config.DeviceName,
                FamilyName = _config.FamilyName,
                SecretHotkey = string.IsNullOrWhiteSpace(_config.FamilySecurity.SecretHotkey)
                    ? "Ctrl+Alt+Shift+U"
                    : _config.FamilySecurity.SecretHotkey,
                ShouldLockScreen = eval.ShouldLock,
                LockReason = eval.LockReason,
                ShowWarningToast = eval.ShowWarning,
                RemainingSeconds = eval.RemainingSeconds,
                TimeMode = _config.TimePolicy.Mode ?? "schedule",
                VoiceWarningEnabled = _config.TimePolicy.VoiceWarningEnabled,
                SessionLimitMinutes = _config.TimePolicy.SessionLimitMinutes,
                SessionId = _config.TimePolicy.SessionId,
                TodayActiveSeconds = todayActive,
                MtdActiveSeconds = mtdActive,
                EffectiveDailyLimitMinutes = eval.EffectiveLimitMinutes,
                IsNetworkBlocked = _config.Controls.MonitoringEnabled && (_firewall.IsBlocked || _config.Controls.NetworkBlocked),
                SoftwareInstallPolicy = _config.Controls.SoftwareInstallPolicy,
                TempAllowInstallUntilUtc = _tempAllowInstallUntilUtc,
                PinLockoutRemainingSeconds = GetPinLockoutRemainingUnlocked(),
                PendingInstaller = _config.Controls.MonitoringEnabled ? _installerGuard.GetActivePrompt() : null,
            };
        }
    }

    public (string DateStr, int ActiveSec, int IdleSec, bool IsMonitoringActive, bool IsLocked, string? LockReason, string? CurrentUser) GetHeartbeatTelemetry()
    {
        lock (_stateLock)
        {
            DateTime localNow = GetDeviceLocalNow(_config.TimePolicy);
            string todayStr = localNow.ToString("yyyy-MM-dd");
            var (todayActive, todayIdle, _) = _store.GetUsage(todayStr);
            var eval = EvaluateLockAndRemaining(_config, localNow, todayActive);
            return (todayStr, todayActive, todayIdle, _config.Controls.MonitoringEnabled, eval.ShouldLock, eval.LockReason, _currentUsername);
        }
    }

    private int GetPinLockoutRemainingUnlocked()
    {
        if (_pinLockoutUntilUtc <= DateTime.UtcNow)
            return 0;
        return (int)Math.Ceiling((_pinLockoutUntilUtc - DateTime.UtcNow).TotalSeconds);
    }

    private static DateTime GetDeviceLocalNow(TimePolicy tp)
    {
        return DateTime.UtcNow.AddMinutes(tp.TimezoneOffsetMinutes);
    }

    private static (bool ShouldLock, string? LockReason, bool ShowWarning, int RemainingSeconds, int EffectiveLimitMinutes)
        EvaluateLockAndRemaining(AgentConfig cfg, DateTime localNow, int todayActiveSeconds)
    {
        if (!cfg.IsPaired || !cfg.Controls.MonitoringEnabled)
            return (false, null, false, 0, 120);

        var tp = cfg.TimePolicy;
        string todayStr = localNow.ToString("yyyy-MM-dd");
        string wdKey = WeekdayKeys[(int)localNow.DayOfWeek];

        int baseLimit = tp.DailyLimitMinutes;
        if (tp.WeekdayLimits != null && tp.WeekdayLimits.TryGetValue(wdKey, out int wdMin))
        {
            baseLimit = wdMin;
        }

        int serverBonus = tp.BonusMinutesDate == todayStr ? tp.BonusMinutesToday : 0;
        int localOfflineBonus = cfg.PendingOfflineBonusDate == todayStr ? cfg.PendingOfflineBonusMinutes : 0;
        int effectiveLimitMin = Math.Max(0, baseLimit + serverBonus + localOfflineBonus);
        int limitSec = effectiveLimitMin * 60;
        int remainingSec = Math.Max(0, limitSec - todayActiveSeconds);

        if (cfg.Controls.ForceLockScreen)
        {
            return (true, "Phụ huynh đang tạm khóa máy tính từ xa", false, remainingSec, effectiveLimitMin);
        }

        // When time_limit_enabled is OFF, computer can be used freely without daily limit or schedule window restrictions
        if (!cfg.Controls.TimeLimitEnabled)
        {
            return (false, null, false, 0, effectiveLimitMin);
        }

        // Per-Session Mode (e.g., 30p, 45p, 60p granted per session)
        if (string.Equals(tp.Mode, "session", StringComparison.OrdinalIgnoreCase))
        {
            int sessLimitMin = Math.Max(1, tp.SessionLimitMinutes);
            int sessLimitSec = sessLimitMin * 60;

            if (!tp.SessionStartedAt.HasValue)
            {
                return (true, "Chưa có phiên sử dụng được cấp — hãy xin phép bố mẹ mở phiên mới", false, 0, sessLimitMin);
            }

            double elapsedSec = Math.Max(0, (DateTime.UtcNow - tp.SessionStartedAt.Value.ToUniversalTime()).TotalSeconds);
            int sessRemainingSec = Math.Max(0, sessLimitSec - (int)Math.Floor(elapsedSec));

            if (sessRemainingSec <= 0)
            {
                return (true, $"Phiên sử dụng ({sessLimitMin} phút) đã hết giờ", false, 0, sessLimitMin);
            }

            int sessWarnThresholdSec = Math.Max(1, tp.WarningMinutesBefore) * 60;
            bool sessShowWarn = sessRemainingSec > 0 && sessRemainingSec <= sessWarnThresholdSec;
            return (false, null, sessShowWarn, sessRemainingSec, sessLimitMin);
        }

        if (!IsInsideAllowedWindows(tp.AllowedWindows, localNow))
        {
            return (true, "Ngoài khung giờ được phép sử dụng máy tính", false, remainingSec, effectiveLimitMin);
        }

        if (todayActiveSeconds >= limitSec)
        {
            return (true, "Thời gian sử dụng máy tính hôm nay đã hết", false, 0, effectiveLimitMin);
        }

        int warnThresholdSec = Math.Max(1, tp.WarningMinutesBefore) * 60;
        bool showWarn = remainingSec > 0 && remainingSec <= warnThresholdSec;
        return (false, null, showWarn, remainingSec, effectiveLimitMin);
    }

    private static bool IsInsideAllowedWindows(List<AllowedTimeWindow>? windows, DateTime localNow)
    {
        if (windows == null || windows.Count == 0)
            return true;

        TimeSpan cur = localNow.TimeOfDay;
        foreach (var w in windows)
        {
            if (!TimeSpan.TryParse(w.Start, out var start) || !TimeSpan.TryParse(w.End, out var end))
                continue;

            if (start <= end)
            {
                if (cur >= start && cur <= end)
                    return true;
            }
            else
            {
                // Overnight window (e.g. 22:00 - 06:00)
                if (cur >= start || cur <= end)
                    return true;
            }
        }
        return false;
    }

    private void UpdateTaskManagerPolicy(bool disableTaskManager)
    {
        if (_lastTaskMgrDisabled == disableTaskManager)
            return;

        _lastTaskMgrDisabled = disableTaskManager;
        try
        {
            foreach (var sid in Registry.Users.GetSubKeyNames())
            {
                if (sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) || sid.Length < 10)
                    continue;

                using var key = Registry.Users.CreateSubKey($@"{sid}\Software\Microsoft\Windows\CurrentVersion\Policies\System");
                if (key != null)
                {
                    if (disableTaskManager)
                        key.SetValue("DisableTaskMgr", 1, RegistryValueKind.DWord);
                    else
                        key.DeleteValue("DisableTaskMgr", throwOnMissingValue: false);
                }
            }
        }
        catch
        {
            // Ignore when running unprivileged
        }
    }
}
