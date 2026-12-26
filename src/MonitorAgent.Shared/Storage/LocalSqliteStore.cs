using Microsoft.Data.Sqlite;
using MonitorAgent.Shared.Models;

namespace MonitorAgent.Shared.Storage;

public class LocalSqliteStore
{
    private readonly string _connectionString;
    private readonly object _dbLock = new();

    public LocalSqliteStore()
    {
        AgentPaths.EnsureSecureDirectories();
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = AgentPaths.SqliteDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();

        InitializeSchema();
    }

    private void InitializeSchema()
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                PRAGMA journal_mode = WAL;

                CREATE TABLE IF NOT EXISTS daily_usage (
                    date TEXT PRIMARY KEY,
                    month TEXT NOT NULL,
                    active_seconds INTEGER NOT NULL DEFAULT 0,
                    idle_seconds INTEGER NOT NULL DEFAULT 0,
                    updated_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS pending_web_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    event_uid TEXT UNIQUE,
                    visited_at TEXT NOT NULL,
                    browser TEXT NOT NULL,
                    url TEXT NOT NULL,
                    domain TEXT NOT NULL,
                    title TEXT NOT NULL,
                    is_incognito_dns INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS pending_software_logs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    event_uid TEXT UNIQUE,
                    timestamp TEXT NOT NULL,
                    event_type TEXT NOT NULL,
                    software_name TEXT NOT NULL,
                    version TEXT NOT NULL,
                    publisher TEXT NOT NULL,
                    installer_path TEXT NOT NULL,
                    note TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS kv_checkpoints (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS software_snapshot (
                    software_key TEXT PRIMARY KEY,
                    software_name TEXT NOT NULL,
                    version TEXT NOT NULL,
                    publisher TEXT NOT NULL
                );
            ";
            cmd.ExecuteNonQuery();
        }
    }

    // ---------------- Usage Tracking (Today & MTD) ----------------

    public (int TodayActive, int TodayIdle, int MtdActive) AddUsageTick(string dateStr, int addActiveSec, int addIdleSec)
    {
        string monthStr = dateStr[..7];
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();

            using (var upsert = conn.CreateCommand())
            {
                upsert.CommandText = @"
                    INSERT INTO daily_usage (date, month, active_seconds, idle_seconds, updated_at)
                    VALUES ($date, $month, $active, $idle, $now)
                    ON CONFLICT(date) DO UPDATE SET
                        active_seconds = active_seconds + $active,
                        idle_seconds = idle_seconds + $idle,
                        updated_at = $now;
                ";
                upsert.Parameters.AddWithValue("$date", dateStr);
                upsert.Parameters.AddWithValue("$month", monthStr);
                upsert.Parameters.AddWithValue("$active", addActiveSec);
                upsert.Parameters.AddWithValue("$idle", addIdleSec);
                upsert.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                upsert.ExecuteNonQuery();
            }

            return ReadUsageUnlocked(conn, dateStr, monthStr);
        }
    }

    public void EnsureServerFloorUsage(string dateStr, int serverTodayActive, int serverMtdActive)
    {
        string monthStr = dateStr[..7];
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();

            var (localToday, _, localMtd) = ReadUsageUnlocked(conn, dateStr, monthStr);
            if (serverTodayActive > localToday)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"
                    INSERT INTO daily_usage (date, month, active_seconds, idle_seconds, updated_at)
                    VALUES ($date, $month, $active, 0, $now)
                    ON CONFLICT(date) DO UPDATE SET
                        active_seconds = MAX(active_seconds, $active),
                        updated_at = $now;
                ";
                cmd.Parameters.AddWithValue("$date", dateStr);
                cmd.Parameters.AddWithValue("$month", monthStr);
                cmd.Parameters.AddWithValue("$active", serverTodayActive);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                cmd.ExecuteNonQuery();
            }

            // Store server MTD baseline offset in case earlier days of the month occurred before local DB existed
            int nonTodayServerMtd = Math.Max(0, serverMtdActive - Math.Max(serverTodayActive, localToday));
            SetCheckpointUnlocked(conn, $"mtd_server_prior_{monthStr}", nonTodayServerMtd.ToString());
        }
    }

    public (int TodayActive, int TodayIdle, int MtdActive) GetUsage(string dateStr)
    {
        string monthStr = dateStr[..7];
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            return ReadUsageUnlocked(conn, dateStr, monthStr);
        }
    }

    private (int TodayActive, int TodayIdle, int MtdActive) ReadUsageUnlocked(SqliteConnection conn, string dateStr, string monthStr)
    {
        int todayActive = 0;
        int todayIdle = 0;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT active_seconds, idle_seconds FROM daily_usage WHERE date = $date;";
            cmd.Parameters.AddWithValue("$date", dateStr);
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                todayActive = r.GetInt32(0);
                todayIdle = r.GetInt32(1);
            }
        }

        int localPriorDays = 0;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COALESCE(SUM(active_seconds), 0) FROM daily_usage WHERE month = $month AND date <> $date;";
            cmd.Parameters.AddWithValue("$month", monthStr);
            cmd.Parameters.AddWithValue("$date", dateStr);
            localPriorDays = Convert.ToInt32(cmd.ExecuteScalar());
        }

        int serverPriorDays = 0;
        string? priorStr = GetCheckpointUnlocked(conn, $"mtd_server_prior_{monthStr}");
        if (int.TryParse(priorStr, out int parsed))
            serverPriorDays = parsed;

        int mtdActive = todayActive + Math.Max(localPriorDays, serverPriorDays);
        return (todayActive, todayIdle, mtdActive);
    }

    // ---------------- Pending Web & Software Logs Queue ----------------

    public void EnqueueWebLogs(IEnumerable<WebHistoryLogItem> items)
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();
            foreach (var item in items)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = @"
                    INSERT OR IGNORE INTO pending_web_logs
                        (event_uid, visited_at, browser, url, domain, title, is_incognito_dns)
                    VALUES ($uid, $at, $browser, $url, $domain, $title, $incog);
                ";
                cmd.Parameters.AddWithValue("$uid", item.EventUid);
                cmd.Parameters.AddWithValue("$at", item.VisitedAt.ToUniversalTime().ToString("O"));
                cmd.Parameters.AddWithValue("$browser", item.Browser);
                cmd.Parameters.AddWithValue("$url", item.Url);
                cmd.Parameters.AddWithValue("$domain", item.Domain);
                cmd.Parameters.AddWithValue("$title", item.Title ?? string.Empty);
                cmd.Parameters.AddWithValue("$incog", item.IsIncognitoDns ? 1 : 0);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void EnqueueSoftwareEvent(SoftwareEventLogItem item)
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT OR IGNORE INTO pending_software_logs
                    (event_uid, timestamp, event_type, software_name, version, publisher, installer_path, note)
                VALUES ($uid, $ts, $type, $name, $ver, $pub, $path, $note);
            ";
            cmd.Parameters.AddWithValue("$uid", string.IsNullOrEmpty(item.EventUid) ? Guid.NewGuid().ToString("N") : item.EventUid);
            cmd.Parameters.AddWithValue("$ts", item.Timestamp.ToUniversalTime().ToString("O"));
            cmd.Parameters.AddWithValue("$type", item.EventType);
            cmd.Parameters.AddWithValue("$name", item.SoftwareName);
            cmd.Parameters.AddWithValue("$ver", item.Version ?? string.Empty);
            cmd.Parameters.AddWithValue("$pub", item.Publisher ?? string.Empty);
            cmd.Parameters.AddWithValue("$path", item.InstallerPath ?? string.Empty);
            cmd.Parameters.AddWithValue("$note", item.Note ?? string.Empty);
            cmd.ExecuteNonQuery();
        }
    }

    public (List<(long RowId, WebHistoryLogItem Item)> WebBatch, List<(long RowId, SoftwareEventLogItem Item)> SwBatch) DequeueBatchPeek(int maxWeb = 200, int maxSw = 100)
    {
        var web = new List<(long, WebHistoryLogItem)>();
        var sw = new List<(long, SoftwareEventLogItem)>();

        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id, event_uid, visited_at, browser, url, domain, title, is_incognito_dns FROM pending_web_logs ORDER BY id ASC LIMIT $lim;";
                cmd.Parameters.AddWithValue("$lim", maxWeb);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    web.Add((r.GetInt64(0), new WebHistoryLogItem
                    {
                        EventUid = r.GetString(1),
                        VisitedAt = DateTime.Parse(r.GetString(2)).ToUniversalTime(),
                        Browser = r.GetString(3),
                        Url = r.GetString(4),
                        Domain = r.GetString(5),
                        Title = r.GetString(6),
                        IsIncognitoDns = r.GetInt32(7) == 1,
                    }));
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id, event_uid, timestamp, event_type, software_name, version, publisher, installer_path, note FROM pending_software_logs ORDER BY id ASC LIMIT $lim;";
                cmd.Parameters.AddWithValue("$lim", maxSw);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    sw.Add((r.GetInt64(0), new SoftwareEventLogItem
                    {
                        EventUid = r.GetString(1),
                        Timestamp = DateTime.Parse(r.GetString(2)).ToUniversalTime(),
                        EventType = r.GetString(3),
                        SoftwareName = r.GetString(4),
                        Version = r.GetString(5),
                        Publisher = r.GetString(6),
                        InstallerPath = r.GetString(7),
                        Note = r.GetString(8),
                    }));
                }
            }
        }

        return (web, sw);
    }

    public void RemoveUploadedLogs(IEnumerable<long> webIds, IEnumerable<long> swIds)
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();

            foreach (var id in webIds)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM pending_web_logs WHERE id = $id;";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }

            foreach (var id in swIds)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM pending_software_logs WHERE id = $id;";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    // ---------------- Checkpoints & Software Inventory Snapshot ----------------

    public string? GetCheckpoint(string key)
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            return GetCheckpointUnlocked(conn, key);
        }
    }

    public void SetCheckpoint(string key, string value)
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            SetCheckpointUnlocked(conn, key, value);
        }
    }

    private static string? GetCheckpointUnlocked(SqliteConnection conn, string key)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM kv_checkpoints WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    private static void SetCheckpointUnlocked(SqliteConnection conn, string key, string value)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO kv_checkpoints (key, value) VALUES ($k, $v)
            ON CONFLICT(key) DO UPDATE SET value = $v;
        ";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    public Dictionary<string, (string Name, string Version, string Publisher)> LoadSoftwareSnapshot()
    {
        var dict = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase);
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT software_key, software_name, version, publisher FROM software_snapshot;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                dict[r.GetString(0)] = (r.GetString(1), r.GetString(2), r.GetString(3));
            }
        }
        return dict;
    }

    public void SaveSoftwareSnapshot(Dictionary<string, (string Name, string Version, string Publisher)> snapshot)
    {
        lock (_dbLock)
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();

            using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM software_snapshot;";
                clear.ExecuteNonQuery();
            }

            foreach (var kv in snapshot)
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = @"
                    INSERT INTO software_snapshot (software_key, software_name, version, publisher)
                    VALUES ($k, $n, $v, $p);
                ";
                ins.Parameters.AddWithValue("$k", kv.Key);
                ins.Parameters.AddWithValue("$n", kv.Value.Name);
                ins.Parameters.AddWithValue("$v", kv.Value.Version);
                ins.Parameters.AddWithValue("$p", kv.Value.Publisher);
                ins.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }
}
