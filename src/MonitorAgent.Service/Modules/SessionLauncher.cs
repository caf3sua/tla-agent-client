using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MonitorAgent.Service.Modules;

/// <summary>
/// Launches MonitorAgent.UI.exe into the active Windows interactive desktop session from Session 0 SYSTEM service
/// if the UI companion process is not currently running (ensuring Stealth UI & Lock Screen cannot be bypassed by killing it).
/// </summary>
public static class SessionLauncher
{
    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(
        IntPtr hExistingToken,
        uint dwDesiredAccess,
        IntPtr lpTokenAttributes,
        int impersonationLevel,
        int tokenType,
        out IntPtr phNewToken);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(
        IntPtr hToken,
        string? lpApplicationName,
        string lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    private const uint MAXIMUM_ALLOWED = 0x02000000;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const uint CREATE_NO_WINDOW = 0x08000000;

    public static bool HasInteractiveUserSession(out uint sessionId)
    {
        sessionId = WTSGetActiveConsoleSessionId();
        return sessionId != 0 && sessionId != 0xFFFFFFFF;
    }

    public static void EnsureUiRunningInActiveSession()
    {
        if (!HasInteractiveUserSession(out uint sessionId))
            return;

        // Check if MonitorAgent.UI is already running in that session
        bool running = false;
        foreach (var p in Process.GetProcessesByName("MonitorAgent.UI"))
        {
            try
            {
                if ((uint)p.SessionId == sessionId)
                    running = true;
            }
            catch { }
            finally { p.Dispose(); }
        }

        if (running)
            return;

        string baseDir = AppContext.BaseDirectory;
        string uiExe = Path.Combine(baseDir, "MonitorAgent.UI.exe");
        if (!File.Exists(uiExe))
        {
            // Fallback sibling folder structure
            uiExe = Path.GetFullPath(Path.Combine(baseDir, "..", "ui", "MonitorAgent.UI.exe"));
        }
        if (!File.Exists(uiExe))
            return;

        IntPtr userToken = IntPtr.Zero;
        IntPtr primaryToken = IntPtr.Zero;
        IntPtr envBlock = IntPtr.Zero;

        try
        {
            if (!WTSQueryUserToken(sessionId, out userToken))
                return;

            if (!DuplicateTokenEx(userToken, MAXIMUM_ALLOWED, IntPtr.Zero, 2 /*SecurityIdentification*/, 1 /*TokenPrimary*/, out primaryToken))
                return;

            CreateEnvironmentBlock(out envBlock, primaryToken, false);

            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = @"winsta0\default",
            };

            string cmdLine = $"\"{uiExe}\" --stealth";
            if (CreateProcessAsUser(
                primaryToken,
                null,
                cmdLine,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW,
                envBlock,
                Path.GetDirectoryName(uiExe),
                ref si,
                out var pi))
            {
                CloseHandle(pi.hProcess);
                CloseHandle(pi.hThread);
            }
        }
        catch
        {
            // Ignore when running outside LocalSystem during local debugging
        }
        finally
        {
            if (envBlock != IntPtr.Zero) DestroyEnvironmentBlock(envBlock);
            if (primaryToken != IntPtr.Zero) CloseHandle(primaryToken);
            if (userToken != IntPtr.Zero) CloseHandle(userToken);
        }
    }
}
