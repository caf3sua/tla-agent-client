using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using MonitorAgent.Shared;
using MonitorAgent.Shared.Models;
using MonitorAgent.Shared.Storage;

namespace MonitorAgent.Service.Modules;

/// <summary>
/// Collects browsing history from Chromium browsers (Chrome, Edge, Cốc Cốc, Brave), Firefox,
/// and Windows DNS Client cache (to capture Incognito/Private browsing domains).
/// </summary>
public class WebHistoryCollector
{
    private readonly LocalSqliteStore _store;
    private readonly ILogger<WebHistoryCollector> _logger;
    private readonly Dictionary<string, DateTime> _recentDnsSeen = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] IgnoredDnsSuffixes =
    {
        "microsoft.com", "windows.com", "windowsupdate.com", "live.com", "office.com",
        "bing.com", "msn.com", "msftconnecttest.com", "msftncsi.com", "azure.com",
        "digicert.com", "letsencrypt.org", "verisign.com", "sectigo.com",
        "gstatic.com", "googleapis.com", "googleusercontent.com", "gvt1.com", "gvt2.com",
        "cloudflare-dns.com", " vercel.app", "vercel.app", "mongodb.net",
        "arpa", "local", "lan", "home", "wpad"
    };

    public WebHistoryCollector(LocalSqliteStore store, ILogger<WebHistoryCollector> logger)
    {
        _store = store;
        _logger = logger;
    }

    public void CollectAll(string? configuredServerUrl)
    {
        var collected = new List<WebHistoryLogItem>();

        try
        {
            CollectBrowserHistories(collected);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Browser history scan error");
        }

        try
        {
            string? serverHost = Uri.TryCreate(configuredServerUrl, UriKind.Absolute, out var u) ? u.Host : null;
            CollectDnsCache(collected, serverHost);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "DNS cache scan error");
        }

        if (collected.Count > 0)
        {
            _store.EnqueueWebLogs(collected);
        }
    }

    private void CollectBrowserHistories(List<WebHistoryLogItem> output)
    {
        string usersRoot = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "..", "Users"));
        if (!Directory.Exists(usersRoot))
            return;

        var chromiumTargets = new (string Browser, string RelPath)[]
        {
            ("chrome", @"AppData\Local\Google\Chrome\User Data"),
            ("edge", @"AppData\Local\Microsoft\Edge\User Data"),
            ("coccoc", @"AppData\Local\CocCoc\Browser\User Data"),
            ("brave", @"AppData\Local\BraveSoftware\Brave-Browser\User Data"),
        };

        foreach (var userDir in Directory.GetDirectories(usersRoot))
        {
            string userName = Path.GetFileName(userDir);
            if (userName.Equals("Public", StringComparison.OrdinalIgnoreCase) ||
                userName.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                userName.Equals("Default User", StringComparison.OrdinalIgnoreCase))
                continue;

            // 1. Chromium-family profiles (Default, Profile 1, Profile 2...)
            foreach (var (browser, relPath) in chromiumTargets)
            {
                string userDataDir = Path.Combine(userDir, relPath);
                if (!Directory.Exists(userDataDir))
                    continue;

                var profileDirs = Directory.GetDirectories(userDataDir)
                    .Where(d =>
                    {
                        string name = Path.GetFileName(d);
                        return name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                               name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase);
                    });

                foreach (var profDir in profileDirs)
                {
                    string historyFile = Path.Combine(profDir, "History");
                    if (File.Exists(historyFile))
                    {
                        ReadChromiumHistoryFile(browser, userName, Path.GetFileName(profDir), historyFile, output);
                    }
                }
            }

            // 2. Mozilla Firefox profiles
            string ffProfilesRoot = Path.Combine(userDir, @"AppData\Roaming\Mozilla\Firefox\Profiles");
            if (Directory.Exists(ffProfilesRoot))
            {
                foreach (var ffProf in Directory.GetDirectories(ffProfilesRoot))
                {
                    string placesFile = Path.Combine(ffProf, "places.sqlite");
                    if (File.Exists(placesFile))
                    {
                        ReadFirefoxHistoryFile(userName, Path.GetFileName(ffProf), placesFile, output);
                    }
                }
            }
        }
    }

    private void ReadChromiumHistoryFile(string browser, string user, string profile, string sourcePath, List<WebHistoryLogItem> output)
    {
        string checkpointKey = $"web_chk_{browser}_{user}_{profile}";
        string? savedChk = _store.GetCheckpoint(checkpointKey);
        long lastTimestamp;

        if (!long.TryParse(savedChk, out lastTimestamp))
        {
            // First scan: start from 1 hour ago in WebKit microseconds (since 1601-01-01 UTC)
            var oneHourAgo = DateTime.UtcNow.AddHours(-1);
            lastTimestamp = (oneHourAgo.Ticks - new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks) / 10;
        }

        string tempFile = Path.Combine(AgentPaths.TempCopyDir, $"hist_{browser}_{Guid.NewGuid():N}.db");
        try
        {
            using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }

            long maxSeen = lastTimestamp;
            var cs = new SqliteConnectionStringBuilder { DataSource = tempFile, Mode = SqliteOpenMode.ReadOnly }.ToString();
            using (var conn = new SqliteConnection(cs))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    SELECT id, url, COALESCE(title, ''), last_visit_time
                    FROM urls
                    WHERE last_visit_time > $last
                    ORDER BY last_visit_time ASC
                    LIMIT 250;
                ";
                cmd.Parameters.AddWithValue("$last", lastTimestamp);

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    long rowId = reader.GetInt64(0);
                    string url = reader.GetString(1);
                    string title = reader.GetString(2);
                    long webkitTime = reader.GetInt64(3);

                    if (webkitTime > maxSeen)
                        maxSeen = webkitTime;

                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                        continue;

                    DateTime visitedUtc = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(webkitTime * 10);

                    output.Add(new WebHistoryLogItem
                    {
                        EventUid = $"{browser}:{user}:{profile}:{rowId}:{webkitTime}",
                        VisitedAt = visitedUtc,
                        Browser = browser,
                        Url = url.Length > 1800 ? url[..1800] : url,
                        Domain = uri.Host.ToLowerInvariant(),
                        Title = title.Length > 450 ? title[..450] : title,
                        IsIncognitoDns = false,
                    });
                }
            }

            if (maxSeen > lastTimestamp)
            {
                _store.SetCheckpoint(checkpointKey, maxSeen.ToString());
            }
        }
        catch
        {
            // Browser may hold transient exclusive write lock during vacuum
        }
        finally
        {
            TryDeleteFile(tempFile);
        }
    }

    private void ReadFirefoxHistoryFile(string user, string profile, string sourcePath, List<WebHistoryLogItem> output)
    {
        string checkpointKey = $"web_chk_firefox_{user}_{profile}";
        string? savedChk = _store.GetCheckpoint(checkpointKey);
        long lastTimestamp;

        if (!long.TryParse(savedChk, out lastTimestamp))
        {
            // PRTime: microseconds since Unix Epoch 1970-01-01 UTC
            lastTimestamp = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeMilliseconds() * 1000;
        }

        string tempFile = Path.Combine(AgentPaths.TempCopyDir, $"hist_ff_{Guid.NewGuid():N}.db");
        try
        {
            using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }

            long maxSeen = lastTimestamp;
            var cs = new SqliteConnectionStringBuilder { DataSource = tempFile, Mode = SqliteOpenMode.ReadOnly }.ToString();
            using (var conn = new SqliteConnection(cs))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    SELECT h.id, p.url, COALESCE(p.title, ''), h.visit_date
                    FROM moz_historyvisits h
                    JOIN moz_places p ON h.place_id = p.id
                    WHERE h.visit_date > $last
                    ORDER BY h.visit_date ASC
                    LIMIT 250;
                ";
                cmd.Parameters.AddWithValue("$last", lastTimestamp);

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    long visitId = reader.GetInt64(0);
                    string url = reader.GetString(1);
                    string title = reader.GetString(2);
                    long prTime = reader.GetInt64(3);

                    if (prTime > maxSeen)
                        maxSeen = prTime;

                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                        continue;

                    DateTime visitedUtc = DateTimeOffset.FromUnixTimeMilliseconds(prTime / 1000).UtcDateTime;

                    output.Add(new WebHistoryLogItem
                    {
                        EventUid = $"firefox:{user}:{profile}:{visitId}",
                        VisitedAt = visitedUtc,
                        Browser = "firefox",
                        Url = url.Length > 1800 ? url[..1800] : url,
                        Domain = uri.Host.ToLowerInvariant(),
                        Title = title.Length > 450 ? title[..450] : title,
                        IsIncognitoDns = false,
                    });
                }
            }

            if (maxSeen > lastTimestamp)
            {
                _store.SetCheckpoint(checkpointKey, maxSeen.ToString());
            }
        }
        catch
        {
            // Ignore transient lock
        }
        finally
        {
            TryDeleteFile(tempFile);
        }
    }

    // ---------------- Windows DNS Client Cache (dnsapi.dll) ----------------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DnsCacheEntry
    {
        public IntPtr pNext;
        public string pszName;
        public ushort wType;
        public ushort wDataLength;
        public uint dwFlags;
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsGetCacheDataTable", CharSet = CharSet.Unicode)]
    private static extern int DnsGetCacheDataTable(out IntPtr ppCacheEntries);

    [DllImport("dnsapi.dll", EntryPoint = "DnsFree")]
    private static extern void DnsFree(IntPtr pData, int freeType);

    private void CollectDnsCache(List<WebHistoryLogItem> output, string? serverHost)
    {
        // Prune domains older than 15 minutes from rolling memory cache
        var now = DateTime.UtcNow;
        var expired = _recentDnsSeen.Where(kv => (now - kv.Value).TotalMinutes > 15).Select(kv => kv.Key).ToList();
        foreach (var k in expired)
            _recentDnsSeen.Remove(k);

        int res = DnsGetCacheDataTable(out IntPtr head);
        if (res == 0 || head == IntPtr.Zero)
            return;

        IntPtr current = head;
        while (current != IntPtr.Zero)
        {
            var entry = Marshal.PtrToStructure<DnsCacheEntry>(current);
            IntPtr next = entry.pNext;

            if (!string.IsNullOrWhiteSpace(entry.pszName))
            {
                string domain = entry.pszName.Trim().TrimEnd('.').ToLowerInvariant();
                if (IsInterestingDomain(domain, serverHost) && !_recentDnsSeen.ContainsKey(domain))
                {
                    _recentDnsSeen[domain] = now;
                    // Bucket UID per 15-minute window so identical DNS queries aren't duplicated
                    long bucket = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 900;
                    output.Add(new WebHistoryLogItem
                    {
                        EventUid = $"dns:{domain}:{bucket}",
                        VisitedAt = now,
                        Browser = "dns",
                        Url = $"https://{domain}",
                        Domain = domain,
                        Title = $"Truy vấn DNS ({domain})",
                        IsIncognitoDns = true,
                    });
                }
            }

            // Free individual struct node allocated by dnsapi
            Marshal.FreeHGlobal(current);
            current = next;
        }
    }

    private static bool IsInterestingDomain(string domain, string? serverHost)
    {
        if (string.IsNullOrWhiteSpace(domain) || !domain.Contains('.'))
            return false;
        if (!string.IsNullOrEmpty(serverHost) && domain.Equals(serverHost, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var suffix in IgnoredDnsSuffixes)
        {
            string cleanSuffix = suffix.Trim();
            if (domain.Equals(cleanSuffix, StringComparison.OrdinalIgnoreCase) ||
                domain.EndsWith("." + cleanSuffix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
