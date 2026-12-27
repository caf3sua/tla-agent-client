using System.Security.AccessControl;
using System.Security.Principal;

namespace MonitorAgent.Shared;

public static class AgentPaths
{
    public const string PipeName = "TlaMonitorAgentIpc";
    public const string AgentVersion = "1.3.0";

    public static string DataRoot
    {
        get
        {
            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(common, "TlaMonitorAgent");
        }
    }

    public static string VaultDir => Path.Combine(DataRoot, "vault");
    public static string ConfigFilePath => Path.Combine(VaultDir, "agent_config.dat");
    public static string SqliteDbPath => Path.Combine(DataRoot, "agent_cache.db");
    public static string TempCopyDir => Path.Combine(DataRoot, "tmp");
    public static string TtsCacheDir => Path.Combine(DataRoot, "tts_cache");

    public static void EnsureSecureDirectories()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(VaultDir);
        Directory.CreateDirectory(TempCopyDir);
        Directory.CreateDirectory(TtsCacheDir);

        try
        {
            // Restrict VaultDir strictly to SYSTEM and Administrators so non-admin users cannot read DPAPI files
            var dirInfo = new DirectoryInfo(VaultDir);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            security.AddAccessRule(new FileSystemAccessRule(
                systemSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            security.AddAccessRule(new FileSystemAccessRule(
                adminsSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
        }
        catch
        {
            // Ignore ACL adjustment failure when running unprivileged during local dev testing
        }
    }
}
