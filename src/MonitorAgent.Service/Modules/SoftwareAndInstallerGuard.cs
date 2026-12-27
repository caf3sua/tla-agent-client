using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using MonitorAgent.Shared.Models;
using MonitorAgent.Shared.Storage;

namespace MonitorAgent.Service.Modules;

/// <summary>
/// 1) Tracks newly installed or uninstalled software via HKLM & HKU Registry Uninstall hives.
/// 2) Detects newly launched installer processes in interactive user sessions, freezes them immediately
///    via NtSuspendProcess(ntdll.dll), and either blocks them or prompts for Parent Master PIN.
/// </summary>
public class SoftwareAndInstallerGuard
{
    private readonly LocalSqliteStore _store;
    private readonly ILogger<SoftwareAndInstallerGuard> _logger;

    private readonly HashSet<int> _seenPids = new();
    private readonly HashSet<int> _approvedPids = new();
    private readonly Dictionary<int, PendingInstallerPrompt> _suspendedInstallers = new();
    private readonly object _guardLock = new();
    private DateTime _approveSubprocessesUntilUtc = DateTime.MinValue;

    private static readonly string[] InstallerNameKeywords =
    {
        "setup", "install", "autorun", "bootstrapper", "deploy"
    };

    private static readonly string[] InstallerMetadataKeywords =
    {
        "Inno Setup", "Nullsoft Install System", "NSIS", "InstallShield",
        "Setup", "Installer", "WiX Burn", "Squirrel"
    };

    [DllImport("ntdll.dll", PreserveSig = true)]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll", PreserveSig = true)]
    private static extern int NtResumeProcess(IntPtr processHandle);

    public SoftwareAndInstallerGuard(LocalSqliteStore store, ILogger<SoftwareAndInstallerGuard> logger)
    {
        _store = store;
        _logger = logger;

        // Seed existing running processes on service startup so we don't inspect pre-existing processes
        foreach (var p in Process.GetProcesses())
        {
            try { _seenPids.Add(p.Id); } catch { }
            finally { p.Dispose(); }
        }
    }

    public PendingInstallerPrompt? GetActivePrompt()
    {
        lock (_guardLock)
        {
            // Clean up any dead processes or prompts timed out > 90 seconds
            var now = DateTime.UtcNow;
            var expired = _suspendedInstallers.Values
                .Where(p => (now - p.DetectedAtUtc).TotalSeconds > 90)
                .ToList();

            foreach (var exp in expired)
            {
                TerminateInstallerInternal(exp.ProcessId, exp.ProcessName, exp.ExecutablePath,
                    "Hết thời gian chờ nhập Mã PIN Phụ huynh (90s) -> Tự động hủy cài đặt");
            }

            return _suspendedInstallers.Values.OrderBy(x => x.DetectedAtUtc).FirstOrDefault();
        }
    }

    public void ResumeAllOnInactive()
    {
        lock (_guardLock)
        {
            if (_suspendedInstallers.Count == 0)
                return;

            foreach (var item in _suspendedInstallers.Values.ToList())
            {
                try
                {
                    using var proc = Process.GetProcessById(item.ProcessId);
                    NtResumeProcess(proc.Handle);
                }
                catch { }
            }
            _suspendedInstallers.Clear();
        }
    }

    public void ScanRunningProcessesForInstallers(string policy, DateTime? tempAllowUntilUtc, Action requestImmediateLogFlush)
    {
        bool tempAllowed = tempAllowUntilUtc.HasValue && tempAllowUntilUtc.Value > DateTime.UtcNow;
        bool recentParentApproval = _approveSubprocessesUntilUtc > DateTime.UtcNow;

        var processes = Process.GetProcesses();
        var activeIds = new HashSet<int>();

        foreach (var proc in processes)
        {
            try
            {
                activeIds.Add(proc.Id);
                if (_seenPids.Contains(proc.Id))
                    continue;

                _seenPids.Add(proc.Id);

                // Only guard interactive user sessions (SessionId > 0), never Session 0 Windows Update/SYSTEM
                if (proc.SessionId == 0)
                    continue;

                if (policy == "allow" || tempAllowed || recentParentApproval || _approvedPids.Contains(proc.Id))
                    continue;

                string procName = proc.ProcessName;
                if (procName.StartsWith("MonitorAgent", StringComparison.OrdinalIgnoreCase) ||
                    procName.Equals("ISCC", StringComparison.OrdinalIgnoreCase) ||
                    procName.Equals("Compil32", StringComparison.OrdinalIgnoreCase))
                    continue;

                string exePath = TryGetMainModuleFileName(proc);
                if (!IsLikelyInstaller(procName, exePath))
                    continue;

                if (policy == "block_all")
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    _store.EnqueueSoftwareEvent(new SoftwareEventLogItem
                    {
                        EventUid = $"blk:{proc.Id}:{DateTime.UtcNow.Ticks}",
                        Timestamp = DateTime.UtcNow,
                        EventType = "install_blocked",
                        SoftwareName = Path.GetFileName(string.IsNullOrEmpty(exePath) ? procName + ".exe" : exePath),
                        InstallerPath = exePath,
                        Note = "Chặn tự động theo chế độ 'Cấm cài đặt toàn bộ'",
                    });
                    requestImmediateLogFlush();
                    _logger.LogWarning("Blocked installer in block_all mode: {Name} ({Path})", procName, exePath);
                }
                else if (policy == "require_password")
                {
                    // Freeze installer immediately via NtSuspendProcess
                    NtSuspendProcess(proc.Handle);
                    lock (_guardLock)
                    {
                        _suspendedInstallers[proc.Id] = new PendingInstallerPrompt
                        {
                            ProcessId = proc.Id,
                            ProcessName = Path.GetFileName(string.IsNullOrEmpty(exePath) ? procName + ".exe" : exePath),
                            ExecutablePath = exePath,
                            DetectedAtUtc = DateTime.UtcNow,
                        };
                    }
                    _logger.LogInformation("Suspended installer PID {Pid} ({Name}) awaiting Parent PIN", proc.Id, procName);
                }
            }
            catch
            {
                // Process exited or inaccessible
            }
            finally
            {
                proc.Dispose();
            }
        }

        // Prune exited PIDs from memory
        _seenPids.IntersectWith(activeIds);
        _approvedPids.IntersectWith(activeIds);
    }

    public bool ResolveSuspendedInstaller(int pid, bool approve, Action requestImmediateLogFlush)
    {
        lock (_guardLock)
        {
            if (!_suspendedInstallers.TryGetValue(pid, out var info))
                return false;

            _suspendedInstallers.Remove(pid);

            if (approve)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    NtResumeProcess(proc.Handle);
                    _approvedPids.Add(pid);
                    // Allow child installer sub-processes for 10 minutes while setup completes
                    _approveSubprocessesUntilUtc = DateTime.UtcNow.AddMinutes(10);
                }
                catch { }

                _store.EnqueueSoftwareEvent(new SoftwareEventLogItem
                {
                    EventUid = $"apr:{pid}:{DateTime.UtcNow.Ticks}",
                    Timestamp = DateTime.UtcNow,
                    EventType = "install_approved",
                    SoftwareName = info.ProcessName,
                    InstallerPath = info.ExecutablePath,
                    Note = "Phụ huynh đã nhập đúng Mã PIN cho phép cài đặt",
                });
                requestImmediateLogFlush();
                return true;
            }
            else
            {
                TerminateInstallerInternal(pid, info.ProcessName, info.ExecutablePath,
                    "Bị hủy cài đặt do từ chối hoặc không có Mã PIN Phụ huynh");
                requestImmediateLogFlush();
                return true;
            }
        }
    }

    private void TerminateInstallerInternal(int pid, string name, string path, string reason)
    {
        _suspendedInstallers.Remove(pid);
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.Kill(entireProcessTree: true);
        }
        catch { }

        _store.EnqueueSoftwareEvent(new SoftwareEventLogItem
        {
            EventUid = $"blk:{pid}:{DateTime.UtcNow.Ticks}",
            Timestamp = DateTime.UtcNow,
            EventType = "install_blocked",
            SoftwareName = name,
            InstallerPath = path,
            Note = reason,
        });
    }

    private static string TryGetMainModuleFileName(Process proc)
    {
        try
        {
            return proc.MainModule?.FileName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsLikelyInstaller(string processName, string exePath)
    {
        string lowerName = processName.ToLowerInvariant();

        // Windows MSI installer running in user session
        if (lowerName == "msiexec")
            return true;

        // Ignore core Windows OS binaries (explorer, svchost, taskhostw, etc.)
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(exePath) && exePath.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
            return false;

        // Ignore already-installed apps running normally from Program Files unless named setup/uninstall
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        bool inProgramFiles = !string.IsNullOrEmpty(exePath) &&
            (exePath.StartsWith(pf, StringComparison.OrdinalIgnoreCase) ||
             exePath.StartsWith(pf86, StringComparison.OrdinalIgnoreCase));

        if (!inProgramFiles)
        {
            foreach (var kw in InstallerNameKeywords)
            {
                if (lowerName.Contains(kw))
                    return true;
            }
        }

        if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath) && !inProgramFiles)
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(exePath);
                string combined = $"{vi.FileDescription} | {vi.ProductName} | {vi.Comments} | {vi.CompanyName}";
                foreach (var meta in InstallerMetadataKeywords)
                {
                    if (combined.Contains(meta, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
        }

        return false;
    }

    // ---------------- Registry Software Inventory Diff ----------------

    public void ScanInstalledSoftwareChanges()
    {
        try
        {
            var current = ReadAllUninstallEntries();
            var previous = _store.LoadSoftwareSnapshot();

            bool isFirstBaseline = _store.GetCheckpoint("software_baseline_initialized") != "1";
            if (!isFirstBaseline)
            {
                var now = DateTime.UtcNow;

                // Newly installed software
                foreach (var kv in current)
                {
                    if (!previous.ContainsKey(kv.Key))
                    {
                        _store.EnqueueSoftwareEvent(new SoftwareEventLogItem
                        {
                            EventUid = $"inst:{kv.Key}:{now:yyyyMMddHHmm}",
                            Timestamp = now,
                            EventType = "installed",
                            SoftwareName = kv.Value.Name,
                            Version = kv.Value.Version,
                            Publisher = kv.Value.Publisher,
                            Note = "Phát hiện phần mềm mới cài đặt trên máy",
                        });
                    }
                }

                // Uninstalled software
                foreach (var kv in previous)
                {
                    if (!current.ContainsKey(kv.Key))
                    {
                        _store.EnqueueSoftwareEvent(new SoftwareEventLogItem
                        {
                            EventUid = $"uninst:{kv.Key}:{now:yyyyMMddHHmm}",
                            Timestamp = now,
                            EventType = "uninstalled",
                            SoftwareName = kv.Value.Name,
                            Version = kv.Value.Version,
                            Publisher = kv.Value.Publisher,
                            Note = "Phát hiện phần mềm đã bị gỡ khỏi máy",
                        });
                    }
                }
            }

            _store.SaveSoftwareSnapshot(current);
            if (isFirstBaseline)
            {
                _store.SetCheckpoint("software_baseline_initialized", "1");
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Registry software scan error");
        }
    }

    private static Dictionary<string, (string Name, string Version, string Publisher)> ReadAllUninstallEntries()
    {
        var map = new Dictionary<string, (string Name, string Version, string Publisher)>(StringComparer.OrdinalIgnoreCase);

        ReadUninstallSubKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", map);
        ReadUninstallSubKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", map);

        // Scan per-user hives in HKEY_USERS
        try
        {
            foreach (var sid in Registry.Users.GetSubKeyNames())
            {
                if (sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) || sid.Length < 10)
                    continue;
                ReadUninstallSubKey(Registry.Users, $@"{sid}\Software\Microsoft\Windows\CurrentVersion\Uninstall", map);
            }
        }
        catch { }

        return map;
    }

    private static void ReadUninstallSubKey(
        RegistryKey root,
        string subKeyPath,
        Dictionary<string, (string Name, string Version, string Publisher)> map)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath);
            if (key == null) return;

            foreach (var childName in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(childName);
                    if (sub == null) continue;

                    string? displayName = sub.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName))
                        continue;

                    int? systemComponent = sub.GetValue("SystemComponent") as int?;
                    if (systemComponent == 1)
                        continue;

                    string version = (sub.GetValue("DisplayVersion") as string) ?? string.Empty;
                    string publisher = (sub.GetValue("Publisher") as string) ?? string.Empty;
                    string normKey = displayName.Trim().ToLowerInvariant();

                    map[normKey] = (displayName.Trim(), version.Trim(), publisher.Trim());
                }
                catch { }
            }
        }
        catch { }
    }
}
