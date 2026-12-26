using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MonitorAgent.Shared.Models;

namespace MonitorAgent.Shared.Security;

public static class PinHasher
{
    /// <summary>
    /// Verifies PBKDF2-HMAC-SHA256 hash formatted as: pbkdf2_sha256$iterations$salt_hex$hash_hex
    /// 100% compatible with Python FastAPI hash_master_pin().
    /// </summary>
    public static bool VerifyPin(string? pin, string? storedHash)
    {
        if (string.IsNullOrWhiteSpace(pin) || string.IsNullOrWhiteSpace(storedHash))
            return false;

        try
        {
            var parts = storedHash.Trim().Split('$');
            if (parts.Length != 4 || parts[0] != "pbkdf2_sha256")
                return false;

            int iterations = int.Parse(parts[1]);
            byte[] salt = Convert.FromHexString(parts[2]);
            byte[] expected = Convert.FromHexString(parts[3]);

            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(pin.Trim()),
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }
}

public static class DpapiConfigStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TlaMonitorAgent_DPAPI_v1_2026");
    private static readonly object FileLock = new();

    public static AgentConfig Load()
    {
        lock (FileLock)
        {
            AgentPaths.EnsureSecureDirectories();
            if (!File.Exists(AgentPaths.ConfigFilePath))
                return new AgentConfig();

            try
            {
                byte[] encrypted = File.ReadAllBytes(AgentPaths.ConfigFilePath);
                byte[] plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.LocalMachine);
                string json = Encoding.UTF8.GetString(plain);
                return JsonSerializer.Deserialize<AgentConfig>(json) ?? new AgentConfig();
            }
            catch
            {
                return new AgentConfig();
            }
        }
    }

    public static void Save(AgentConfig config)
    {
        lock (FileLock)
        {
            AgentPaths.EnsureSecureDirectories();
            string json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = false });
            byte[] plain = Encoding.UTF8.GetBytes(json);
            byte[] encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.LocalMachine);
            File.WriteAllBytes(AgentPaths.ConfigFilePath, encrypted);
        }
    }
}
