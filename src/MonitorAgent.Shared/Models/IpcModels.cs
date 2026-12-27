namespace MonitorAgent.Shared.Models;

public class PendingInstallerPrompt
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public DateTime DetectedAtUtc { get; set; }
}

public class UiStateSnapshot
{
    public bool IsPaired { get; set; }
    public bool IsMonitoringEnabled { get; set; } = true;
    public bool IsWebHistoryEnabled { get; set; } = true;
    public bool IsTimeLimitEnabled { get; set; } = true;
    public string ServerUrl { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string FamilyName { get; set; } = string.Empty;
    public string SecretHotkey { get; set; } = "Ctrl+Alt+Shift+U";

    public bool ShouldLockScreen { get; set; }
    public string? LockReason { get; set; }

    public bool ShowWarningToast { get; set; }
    public int RemainingSeconds { get; set; }
    public string TimeMode { get; set; } = "schedule";
    public bool VoiceWarningEnabled { get; set; } = true;
    public int SessionLimitMinutes { get; set; } = 60;
    public string? SessionId { get; set; }

    public int TodayActiveSeconds { get; set; }
    public int MtdActiveSeconds { get; set; }
    public int EffectiveDailyLimitMinutes { get; set; }

    public bool IsNetworkBlocked { get; set; }
    public string SoftwareInstallPolicy { get; set; } = "require_password";
    public DateTime? TempAllowInstallUntilUtc { get; set; }

    public int PinLockoutRemainingSeconds { get; set; }
    public PendingInstallerPrompt? PendingInstaller { get; set; }
}

public class IpcRequest
{
    public string Command { get; set; } = "GET_STATUS";

    // Sent with GET_STATUS from interactive User Session
    public int UserIdleSeconds { get; set; }
    public string? CurrentUsername { get; set; }

    // Sent with PAIR
    public string? ServerUrl { get; set; }
    public string? PairingCode { get; set; }

    // Sent with VERIFY_PIN / LOCAL_OVERRIDE / RESOLVE_INSTALLER / VERIFY_UNINSTALL
    public string? Pin { get; set; }
    public string? Context { get; set; }

    // Sent with LOCAL_OVERRIDE
    public bool? SetMonitoringEnabled { get; set; }
    public bool UnlockForceLock { get; set; }
    public bool UnblockNetwork { get; set; }
    public int AddBonusMinutes { get; set; }
    public bool TempAllowInstall15Min { get; set; }
    public string? NewServerUrl { get; set; }

    // Sent with RESOLVE_INSTALLER
    public int InstallerProcessId { get; set; }
    public bool ApproveInstaller { get; set; }
}

public class IpcResponse
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public bool PinValid { get; set; }
    public int LockoutRemainingSeconds { get; set; }
    public UiStateSnapshot? State { get; set; }
}
