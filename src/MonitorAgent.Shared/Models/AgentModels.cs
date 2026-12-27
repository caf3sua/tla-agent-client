using System.Text.Json.Serialization;

namespace MonitorAgent.Shared.Models;

public class AllowedTimeWindow
{
    [JsonPropertyName("start")]
    public string Start { get; set; } = "07:00";

    [JsonPropertyName("end")]
    public string End { get; set; } = "21:30";
}

public class DeviceControls
{
    [JsonPropertyName("monitoring_enabled")]
    public bool MonitoringEnabled { get; set; } = true;

    [JsonPropertyName("web_history_enabled")]
    public bool WebHistoryEnabled { get; set; } = true;

    [JsonPropertyName("time_limit_enabled")]
    public bool TimeLimitEnabled { get; set; } = true;

    [JsonPropertyName("force_lock_screen")]
    public bool ForceLockScreen { get; set; }

    [JsonPropertyName("network_blocked")]
    public bool NetworkBlocked { get; set; }

    [JsonPropertyName("software_install_policy")]
    public string SoftwareInstallPolicy { get; set; } = "require_password";
}

public class TimePolicy
{
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "schedule";

    [JsonPropertyName("daily_limit_minutes")]
    public int DailyLimitMinutes { get; set; } = 120;

    [JsonPropertyName("weekday_limits")]
    public Dictionary<string, int>? WeekdayLimits { get; set; }

    [JsonPropertyName("allowed_windows")]
    public List<AllowedTimeWindow> AllowedWindows { get; set; } = new() { new AllowedTimeWindow() };

    [JsonPropertyName("warning_minutes_before")]
    public int WarningMinutesBefore { get; set; } = 5;

    [JsonPropertyName("voice_warning_enabled")]
    public bool VoiceWarningEnabled { get; set; } = true;

    [JsonPropertyName("session_limit_minutes")]
    public int SessionLimitMinutes { get; set; } = 60;

    [JsonPropertyName("session_started_at")]
    public DateTime? SessionStartedAt { get; set; }

    [JsonPropertyName("session_id")]
    public string? SessionId { get; set; }

    [JsonPropertyName("bonus_minutes_date")]
    public string? BonusMinutesDate { get; set; }

    [JsonPropertyName("bonus_minutes_today")]
    public int BonusMinutesToday { get; set; }

    [JsonPropertyName("timezone_offset_minutes")]
    public int TimezoneOffsetMinutes { get; set; } = 420;
}

public class FamilySecuritySync
{
    [JsonPropertyName("master_pin_hash")]
    public string MasterPinHash { get; set; } = string.Empty;

    [JsonPropertyName("secret_hotkey")]
    public string SecretHotkey { get; set; } = "Ctrl+Alt+Shift+U";

    [JsonPropertyName("security_version")]
    public int SecurityVersion { get; set; } = 1;
}

public class AgentConfig
{
    public string ServerUrl { get; set; } = "http://localhost:8000";
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceToken { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string FamilyId { get; set; } = string.Empty;
    public string FamilyName { get; set; } = string.Empty;

    public int PolicyVersion { get; set; } = 0;
    public DeviceControls Controls { get; set; } = new();
    public TimePolicy TimePolicy { get; set; } = new();
    public FamilySecuritySync FamilySecurity { get; set; } = new();

    // Local offline override buffer when offline
    public bool? PendingOfflineMonitoringEnabled { get; set; }
    public int PendingOfflineBonusMinutes { get; set; }
    public string? PendingOfflineBonusDate { get; set; }
    public bool PendingOfflineUnlockForce { get; set; }
    public bool PendingOfflineUnblockNetwork { get; set; }
    public string? PendingOfflineNote { get; set; }

    public bool IsPaired => !string.IsNullOrWhiteSpace(DeviceId) && !string.IsNullOrWhiteSpace(DeviceToken);
}

// ---------------- Server REST DTOs ----------------

public class AgentPairApiRequest
{
    [JsonPropertyName("pairing_code")]
    public string PairingCode { get; set; } = string.Empty;

    [JsonPropertyName("hostname")]
    public string Hostname { get; set; } = string.Empty;

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = string.Empty;

    [JsonPropertyName("agent_version")]
    public string AgentVersion { get; set; } = AgentPaths.AgentVersion;
}

public class AgentPairApiResponse
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("device_token")]
    public string DeviceToken { get; set; } = string.Empty;

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = string.Empty;

    [JsonPropertyName("family_id")]
    public string FamilyId { get; set; } = string.Empty;

    [JsonPropertyName("family_name")]
    public string FamilyName { get; set; } = string.Empty;

    [JsonPropertyName("policy_version")]
    public int PolicyVersion { get; set; }

    [JsonPropertyName("controls")]
    public DeviceControls Controls { get; set; } = new();

    [JsonPropertyName("time_policy")]
    public TimePolicy TimePolicy { get; set; } = new();

    [JsonPropertyName("family_security")]
    public FamilySecuritySync FamilySecurity { get; set; } = new();
}

public class AgentHeartbeatApiRequest
{
    [JsonPropertyName("policy_version")]
    public int PolicyVersion { get; set; }

    [JsonPropertyName("force_sync")]
    public bool ForceSync { get; set; }

    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("active_seconds_today")]
    public int ActiveSecondsToday { get; set; }

    [JsonPropertyName("idle_seconds_today")]
    public int IdleSecondsToday { get; set; }

    [JsonPropertyName("is_monitoring_active")]
    public bool IsMonitoringActive { get; set; } = true;

    [JsonPropertyName("is_screen_locked")]
    public bool IsScreenLocked { get; set; }

    [JsonPropertyName("lock_reason")]
    public string? LockReason { get; set; }

    [JsonPropertyName("is_network_blocked")]
    public bool IsNetworkBlocked { get; set; }

    [JsonPropertyName("current_user")]
    public string? CurrentUser { get; set; }

    [JsonPropertyName("agent_version")]
    public string AgentVersion { get; set; } = AgentPaths.AgentVersion;
}

public class AgentHeartbeatApiResponse
{
    [JsonPropertyName("changed")]
    public bool Changed { get; set; }

    [JsonPropertyName("policy_version")]
    public int PolicyVersion { get; set; }

    [JsonPropertyName("today_active_seconds")]
    public int TodayActiveSeconds { get; set; }

    [JsonPropertyName("mtd_active_seconds")]
    public int MtdActiveSeconds { get; set; }

    [JsonPropertyName("controls")]
    public DeviceControls? Controls { get; set; }

    [JsonPropertyName("time_policy")]
    public TimePolicy? TimePolicy { get; set; }

    [JsonPropertyName("family_security")]
    public FamilySecuritySync? FamilySecurity { get; set; }
}

public class AgentLocalOverrideApiRequest
{
    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("set_monitoring_enabled")]
    public bool? SetMonitoringEnabled { get; set; }

    [JsonPropertyName("unlock_force_lock")]
    public bool UnlockForceLock { get; set; }

    [JsonPropertyName("unblock_network")]
    public bool UnblockNetwork { get; set; }

    [JsonPropertyName("start_session_minutes")]
    public int? StartSessionMinutes { get; set; }

    [JsonPropertyName("add_bonus_minutes")]
    public int AddBonusMinutes { get; set; }

    [JsonPropertyName("allow_install_temporarily")]
    public bool AllowInstallTemporarily { get; set; }

    [JsonPropertyName("note")]
    public string? Note { get; set; }
}

public class WebHistoryLogItem
{
    [JsonPropertyName("event_uid")]
    public string EventUid { get; set; } = string.Empty;

    [JsonPropertyName("visited_at")]
    public DateTime VisitedAt { get; set; }

    [JsonPropertyName("browser")]
    public string Browser { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("domain")]
    public string Domain { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("is_incognito_dns")]
    public bool IsIncognitoDns { get; set; }
}

public class SoftwareEventLogItem
{
    [JsonPropertyName("event_uid")]
    public string EventUid { get; set; } = string.Empty;

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }

    [JsonPropertyName("event_type")]
    public string EventType { get; set; } = string.Empty;

    [JsonPropertyName("software_name")]
    public string SoftwareName { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("publisher")]
    public string Publisher { get; set; } = string.Empty;

    [JsonPropertyName("installer_path")]
    public string InstallerPath { get; set; } = string.Empty;

    [JsonPropertyName("note")]
    public string Note { get; set; } = string.Empty;
}

public class AgentLogBatchApiRequest
{
    [JsonPropertyName("web_histories")]
    public List<WebHistoryLogItem> WebHistories { get; set; } = new();

    [JsonPropertyName("software_events")]
    public List<SoftwareEventLogItem> SoftwareEvents { get; set; } = new();
}
