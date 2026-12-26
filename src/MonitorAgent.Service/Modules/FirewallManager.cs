using System.Net;
using System.Net.Sockets;
using System.Diagnostics;

namespace MonitorAgent.Service.Modules;

/// <summary>
/// Blocks all outbound internet access via Windows Firewall while whitelisting the Control Server IPs
/// (plus DNS port 53 and DHCP 67-68) using complement IP ranges so Windows Firewall explicit-block precedence
/// never severs the Agent's own heartbeat connection to Vercel.
/// </summary>
public class FirewallManager
{
    private const string RulePrefix = "TLA_MonitorAgent_NetBlock";
    private static readonly string[] RuleNames =
    {
        $"{RulePrefix}_TCP_v4",
        $"{RulePrefix}_UDP_v4",
        $"{RulePrefix}_TCP_v6",
        $"{RulePrefix}_UDP_v6",
    };

    private readonly ILogger<FirewallManager> _logger;
    private readonly object _syncLock = new();
    private bool _currentlyBlocked;
    private string _lastAllowedIpKey = string.Empty;
    private DateTime _lastDnsRefreshUtc = DateTime.MinValue;

    public bool IsBlocked => _currentlyBlocked;

    public FirewallManager(ILogger<FirewallManager> logger)
    {
        _logger = logger;
    }

    public void ApplyNetworkState(bool shouldBlock, string serverUrl)
    {
        lock (_syncLock)
        {
            if (!shouldBlock)
            {
                if (_currentlyBlocked || HasAnyFirewallRule())
                {
                    RemoveBlockRules();
                }
                _currentlyBlocked = false;
                _lastAllowedIpKey = string.Empty;
                return;
            }

            // Refresh server DNS resolution every 45s while blocked so CDN IP rotation stays whitelisted
            bool needRefresh = !_currentlyBlocked || (DateTime.UtcNow - _lastDnsRefreshUtc).TotalSeconds >= 45;
            if (!needRefresh)
                return;

            var allowedV4 = ResolveWhitelistedIpv4(serverUrl);
            string ipKey = string.Join(",", allowedV4.OrderBy(ip => ip));

            if (!_currentlyBlocked || ipKey != _lastAllowedIpKey)
            {
                string complementRanges = BuildIpv4ComplementRanges(allowedV4);
                ApplyBlockRules(complementRanges);
                _lastAllowedIpKey = ipKey;
                _currentlyBlocked = true;
                _logger.LogInformation("Network block active. Whitelisted Server IPv4s: {Ips}", ipKey);
            }

            _lastDnsRefreshUtc = DateTime.UtcNow;
        }
    }

    private static List<uint> ResolveWhitelistedIpv4(string serverUrl)
    {
        var result = new HashSet<uint>();
        // Always exclude loopback 127.0.0.1
        result.Add(IpToUint(IPAddress.Loopback));

        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri))
        {
            try
            {
                var addrs = Dns.GetHostAddresses(uri.Host);
                foreach (var addr in addrs)
                {
                    if (addr.AddressFamily == AddressFamily.InterNetwork)
                    {
                        result.Add(IpToUint(addr));
                    }
                }
            }
            catch
            {
                // Keep existing or loopback if offline
            }
        }

        return result.OrderBy(x => x).ToList();
    }

    private static string BuildIpv4ComplementRanges(List<uint> excludedIps)
    {
        // Exclude 127.0.0.0/8 loopback block and each resolved Server IPv4
        var excludedIntervals = new List<(uint Start, uint End)>
        {
            (IpToUint(IPAddress.Parse("127.0.0.0")), IpToUint(IPAddress.Parse("127.255.255.255"))),
        };

        foreach (uint ip in excludedIps)
        {
            excludedIntervals.Add((ip, ip));
        }

        var merged = excludedIntervals.OrderBy(x => x.Start).ToList();
        var clean = new List<(uint Start, uint End)>();
        foreach (var interval in merged)
        {
            if (clean.Count == 0 || interval.Start > (ulong)clean[^1].End + 1)
            {
                clean.Add(interval);
            }
            else
            {
                var last = clean[^1];
                clean[^1] = (last.Start, Math.Max(last.End, interval.End));
            }
        }

        var ranges = new List<string>();
        ulong cursor = IpToUint(IPAddress.Parse("1.0.0.0"));
        uint maxIp = IpToUint(IPAddress.Parse("255.255.255.254"));

        foreach (var ex in clean)
        {
            if (ex.End < cursor)
                continue;
            if (ex.Start > cursor)
            {
                uint rEnd = ex.Start - 1;
                ranges.Add($"{UintToIp((uint)cursor)}-{UintToIp(rEnd)}");
            }
            cursor = (ulong)ex.End + 1;
        }

        if (cursor <= maxIp)
        {
            ranges.Add($"{UintToIp((uint)cursor)}-{UintToIp(maxIp)}");
        }

        return string.Join(",", ranges);
    }

    private void ApplyBlockRules(string ipv4ComplementRanges)
    {
        RemoveBlockRules();

        // Block all TCP ports except DNS (53) to all non-whitelisted IPv4s
        RunNetsh($"advfirewall firewall add rule name=\"{RuleNames[0]}\" dir=out action=block protocol=TCP remoteport=1-52,54-65535 remoteip={ipv4ComplementRanges} profile=any");

        // Block all UDP ports except DNS (53) & DHCP (67-68) to all non-whitelisted IPv4s
        RunNetsh($"advfirewall firewall add rule name=\"{RuleNames[1]}\" dir=out action=block protocol=UDP remoteport=1-52,54-66,69-65535 remoteip={ipv4ComplementRanges} profile=any");

        // Block IPv6 outbound (except DNS 53) so browsers don't bypass via IPv6
        RunNetsh($"advfirewall firewall add rule name=\"{RuleNames[2]}\" dir=out action=block protocol=TCP remoteport=1-52,54-65535 remoteip=2000::/3 profile=any");
        RunNetsh($"advfirewall firewall add rule name=\"{RuleNames[3]}\" dir=out action=block protocol=UDP remoteport=1-52,54-65535 remoteip=2000::/3 profile=any");
    }

    public void RemoveBlockRules()
    {
        foreach (var rule in RuleNames)
        {
            RunNetsh($"advfirewall firewall delete rule name=\"{rule}\"");
        }
    }

    private static bool HasAnyFirewallRule()
    {
        var output = RunNetsh($"advfirewall firewall show rule name=\"{RuleNames[0]}\"");
        return output.Contains(RuleNames[0], StringComparison.OrdinalIgnoreCase);
    }

    private static string RunNetsh(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh.exe",
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc == null) return string.Empty;
            string stdout = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(4000);
            return stdout;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static uint IpToUint(IPAddress ip)
    {
        byte[] bytes = ip.GetAddressBytes();
        if (BitConverter.IsLittleEndian)
            Array.Reverse(bytes);
        return BitConverter.ToUInt32(bytes, 0);
    }

    private static string UintToIp(uint val)
    {
        byte[] bytes = BitConverter.GetBytes(val);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(bytes);
        return new IPAddress(bytes).ToString();
    }
}
