using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using MonitorAgent.UI.Helpers;
using MonitorAgent.UI.Windows;

namespace MonitorAgent.UI;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private NativeInputHelper? _inputHook;
    private DispatcherTimer? _pollTimer;

    private PairingWindow? _pairingWindow;
    private WarningToastWindow? _warningToast;
    private readonly List<Window> _lockWindows = new();
    private FullScreenLockWindow? _primaryLockWindow;
    private ParentOfflineControlWindow? _parentMenuWindow;
    private InstallerPinPromptWindow? _installerPromptWindow;

    private UiStateSnapshot? _latestState;
    private bool _pollingInProgress;
    private bool _forcePairArg;
    private readonly HashSet<string> _spokenAlerts = new();
    private string _currentAlertScopeKey = string.Empty;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args.Select(a => a.ToLowerInvariant()).ToArray();

        // Special synchronous mode invoked by Inno Setup Uninstaller
        if (args.Contains("--verify-uninstall"))
        {
            var win = new UninstallPinWindow();
            bool? ok = win.ShowDialog();
            Shutdown(ok == true ? 0 : 1);
            return;
        }

        _forcePairArg = args.Contains("--pair");

        // Ensure single stealth UI instance per Windows user session
        _singleInstanceMutex = new Mutex(true, $@"Local\TlaMonitorAgentUI_{Environment.UserName}", out bool createdNew);
        if (!createdNew && !_forcePairArg)
        {
            Shutdown(0);
            return;
        }

        _inputHook = new NativeInputHelper();
        _inputHook.SecretHotkeyPressed += OnSecretHotkeyPressed;

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5),
        };
        _pollTimer.Tick += async (_, _) => await PollServiceStateAsync();
        _pollTimer.Start();

        _ = PollServiceStateAsync();
    }

    private async Task PollServiceStateAsync()
    {
        if (_pollingInProgress)
            return;
        _pollingInProgress = true;

        try
        {
            int idleSec = NativeInputHelper.GetUserIdleSeconds();
            var resp = await IpcClient.SendAsync(new IpcRequest
            {
                Command = "GET_STATUS",
                UserIdleSeconds = idleSec,
                CurrentUsername = Environment.UserName,
            }, timeoutMs: 2500);

            if (!resp.Ok || resp.State == null)
            {
                // If launched with --pair right after installation and service is warming up, show PairingWindow
                if (_forcePairArg && _pairingWindow == null)
                {
                    ShowPairingWindow("http://localhost:8000");
                }
                return;
            }

            var st = resp.State;
            _latestState = st;

            if (_inputHook != null)
            {
                _inputHook.SecretHotkeySpec = st.SecretHotkey;
                _inputHook.BlockSystemKeys = st.ShouldLockScreen;
            }

            // 1. Pairing Wizard if not paired yet (then goes 100% Stealth once paired!)
            if (!st.IsPaired)
            {
                CloseLockScreens();
                CloseWarningToast();
                ShowPairingWindow(st.ServerUrl);
                return;
            }
            else if (_pairingWindow != null)
            {
                _pairingWindow.Close();
                _pairingWindow = null;
                _forcePairArg = false;
            }

            // 2. Fullscreen Multi-Monitor Lock Screen
            if (st.ShouldLockScreen)
            {
                CloseWarningToast();
                EnsureLockScreensVisible(st);
            }
            else
            {
                CloseLockScreens();

                // 3. 5-Minute / 1-Minute Countdown Toast + Vietnamese Voice Warning
                if (st.ShowWarningToast)
                {
                    EnsureWarningToastVisible(st.RemainingSeconds);
                    MaybeTriggerVoiceWarning(st);
                }
                else
                {
                    CloseWarningToast();
                }
            }

            // 4. Suspended Installer Parent PIN Prompt
            if (st.PendingInstaller != null)
            {
                EnsureInstallerPromptVisible(st.PendingInstaller);
            }
            else if (_installerPromptWindow != null)
            {
                _installerPromptWindow.AllowClose = true;
                _installerPromptWindow.Close();
                _installerPromptWindow = null;
            }
        }
        finally
        {
            _pollingInProgress = false;
        }
    }

    private void ShowPairingWindow(string defaultServerUrl)
    {
        if (_pairingWindow != null)
            return;

        _pairingWindow = new PairingWindow(defaultServerUrl);
        _pairingWindow.Closed += (_, _) => _pairingWindow = null;
        _pairingWindow.Show();
        _pairingWindow.Activate();
    }

    private void EnsureWarningToastVisible(int remainingSeconds)
    {
        if (_warningToast == null)
        {
            _warningToast = new WarningToastWindow();
            _warningToast.Closed += (_, _) => _warningToast = null;
            _warningToast.Show();
        }
        _warningToast.UpdateCountdown(remainingSeconds);
    }

    private void CloseWarningToast()
    {
        if (_warningToast != null)
        {
            _warningToast.Close();
            _warningToast = null;
        }
    }

    private void MaybeTriggerVoiceWarning(UiStateSnapshot st)
    {
        if (!st.VoiceWarningEnabled)
            return;

        // Scope alert deduplication by session_id (in session mode) or today's date (in schedule mode)
        string scopeKey = st.TimeMode == "session" && !string.IsNullOrEmpty(st.SessionId)
            ? $"sess:{st.SessionId}"
            : $"day:{DateTime.Now:yyyy-MM-dd}";

        if (scopeKey != _currentAlertScopeKey)
        {
            _currentAlertScopeKey = scopeKey;
            _spokenAlerts.Clear();
        }

        // Trigger at <= 5 minutes (290–305s window or any time entering <= 5m) and at <= 1 minute (<= 60s)
        if (st.RemainingSeconds <= 300 && st.RemainingSeconds > 60 && _spokenAlerts.Add("5m"))
        {
            _ = VoiceAlertHelper.SpeakMinutesRemainingAsync(5);
        }
        else if (st.RemainingSeconds <= 60 && st.RemainingSeconds > 0 && _spokenAlerts.Add("1m"))
        {
            _ = VoiceAlertHelper.SpeakMinutesRemainingAsync(1);
        }
    }

    private void EnsureLockScreensVisible(UiStateSnapshot st)
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (_lockWindows.Count != screens.Length || _primaryLockWindow == null)
        {
            CloseLockScreens();

            foreach (var scr in screens)
            {
                if (scr.Primary)
                {
                    var mainLock = new FullScreenLockWindow(scr.Bounds, isPrimary: true);
                    _primaryLockWindow = mainLock;
                    _lockWindows.Add(mainLock);
                    mainLock.Show();
                }
                else
                {
                    var shield = new FullScreenLockWindow(scr.Bounds, isPrimary: false);
                    _lockWindows.Add(shield);
                    shield.Show();
                }
            }
        }

        _primaryLockWindow?.UpdateLockStats(
            st.LockReason ?? "Thời gian sử dụng máy tính hôm nay đã hết",
            st.TodayActiveSeconds,
            st.MtdActiveSeconds,
            st.EffectiveDailyLimitMinutes,
            st.DeviceName);

        // Keep lock window topmost unless Parent Offline Menu is currently open above it
        if (_parentMenuWindow == null && _primaryLockWindow != null)
        {
            _primaryLockWindow.Topmost = true;
        }
    }

    private void CloseLockScreens()
    {
        foreach (var w in _lockWindows)
        {
            if (w is FullScreenLockWindow lw)
                lw.AllowProgrammaticClose = true;
            w.Close();
        }
        _lockWindows.Clear();
        _primaryLockWindow = null;
    }

    private void OnSecretHotkeyPressed()
    {
        if (_latestState == null || !_latestState.IsPaired)
            return;

        if (_parentMenuWindow != null)
        {
            _parentMenuWindow.Activate();
            return;
        }

        _parentMenuWindow = new ParentOfflineControlWindow(_latestState);
        _parentMenuWindow.Closed += async (_, _) =>
        {
            _parentMenuWindow = null;
            await PollServiceStateAsync();
        };
        _parentMenuWindow.Show();
        _parentMenuWindow.Activate();
    }

    private void EnsureInstallerPromptVisible(PendingInstallerPrompt prompt)
    {
        if (_installerPromptWindow != null && _installerPromptWindow.CurrentPid == prompt.ProcessId)
            return;

        if (_installerPromptWindow != null)
        {
            _installerPromptWindow.AllowClose = true;
            _installerPromptWindow.Close();
        }

        _installerPromptWindow = new InstallerPinPromptWindow(prompt);
        _installerPromptWindow.Closed += async (_, _) =>
        {
            _installerPromptWindow = null;
            await PollServiceStateAsync();
        };
        _installerPromptWindow.Show();
        _installerPromptWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pollTimer?.Stop();
        _inputHook?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
