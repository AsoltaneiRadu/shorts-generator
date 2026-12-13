using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Arsenal.Data;

public sealed record PublishedTopic(string Equipment, string VideoId, string PublishedOn);

public sealed record ApprovalRecord(bool Approved, string ArgsHash, string Reason);

public sealed record ApprovalMetrics(int Approved, int Rejected, double RejectionRate, double MedianWaitSeconds, double MaxWaitSeconds);

public sealed record CalendarEntry(string VideoId, string Equipment, string ScheduledAt, string Sources);

/// <summary>Memoria dintre sesiuni. Istoricul se scrie doar după un upload aprobat și reușit.</summary>
public sealed class MemoryStore
{
    // O migrare adăugată nu se mai modifică; versiunea este poziția ei în listă.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE preferences (key TEXT PRIMARY KEY, value TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE TABLE approvals (id INTEGER PRIMARY KEY, at TEXT NOT NULL, sha256 TEXT NOT NULL, args_hash TEXT NOT NULL,
            approved INTEGER NOT NULL, reason TEXT NOT NULL, wait_ms INTEGER NOT NULL);
        CREATE TABLE uploads (sha256 TEXT PRIMARY KEY, status TEXT NOT NULL CHECK (status IN ('pending', 'done', 'unknown')),
            video_id TEXT, updated_at TEXT NOT NULL);
        CREATE TABLE publish_history (video_id TEXT PRIMARY KEY, equipment TEXT NOT NULL, published_at TEXT NOT NULL);
        CREATE TABLE calendar (video_id TEXT PRIMARY KEY, equipment TEXT NOT NULL, scheduled_at TEXT NOT NULL, sources TEXT NOT NULL);
        CREATE TABLE task_log (id INTEGER PRIMARY KEY, at TEXT NOT NULL, request TEXT NOT NULL, outcome TEXT NOT NULL,
            tool_calls INTEGER NOT NULL);
        """
    ];

    private readonly string _connection;

    public MemoryStore(string path)
    {
        _connection = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var version = Convert.ToInt32(Command(db, transaction, "PRAGMA user_version").ExecuteScalar(), CultureInfo.InvariantCulture);
        if (version > Migrations.Length) throw new InvalidDataException("Baza de date este dintr-o versiune mai nouă.");
        for (; version < Migrations.Length; version++) Execute(db, transaction, Migrations[version]);
        Execute(db, transaction, $"PRAGMA user_version = {Migrations.Length}");
        transaction.Commit();
    }

    public IReadOnlyDictionary<string, string> Preferences()
    {
        using var db = Open();
        using var reader = Command(db, null, "SELECT key, value FROM preferences ORDER BY key").ExecuteReader();
        var result = new Dictionary<string, string>();
        while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);
        return result;
    }

    public void SetPreference(string key, string value)
    {
        using var db = Open();
        Execute(db, null, "INSERT OR REPLACE INTO preferences VALUES ($1, $2, $3)", key, value, Now());
    }

    public int ForgetPreferences()
    {
        using var db = Open();
        return Execute(db, null, "DELETE FROM preferences");
    }

    /// <summary>Șterge ce ține de subiecte și cereri. Rămân hash-urile de upload, ca același video să nu se urce de două ori.</summary>
    public int ClearHistory()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var count = Execute(db, transaction, "DELETE FROM publish_history");
        Execute(db, transaction, "DELETE FROM calendar");
        Execute(db, transaction, "DELETE FROM task_log");
        transaction.Commit();
        return count;
    }

    public IReadOnlyList<PublishedTopic> Published(int limit = 1000)
    {
        using var db = Open();
        using var reader = Command(db, null,
            "SELECT equipment, video_id, published_at FROM publish_history ORDER BY published_at DESC, video_id LIMIT $1", limit).ExecuteReader();
        var list = new List<PublishedTopic>();
        while (reader.Read()) list.Add(new PublishedTopic(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return list;
    }

    public void RecordApproval(string sha256, string argsHash, bool approved, string reason, TimeSpan wait)
    {
        using var db = Open();
        Execute(db, null, "INSERT INTO approvals (at, sha256, args_hash, approved, reason, wait_ms) VALUES ($1, $2, $3, $4, $5, $6)",
            Now(), sha256, argsHash, approved ? 1 : 0, reason, (long)wait.TotalMilliseconds);
    }

    public ApprovalRecord? LatestApproval(string sha256)
    {
        using var db = Open();
        using var reader = Command(db, null, "SELECT approved, args_hash, reason FROM approvals WHERE sha256 = $1 ORDER BY id DESC LIMIT 1",
            sha256).ExecuteReader();
        return reader.Read() ? new ApprovalRecord(reader.GetInt64(0) == 1, reader.GetString(1), reader.GetString(2)) : null;
    }

    /// <summary>Motivul unei respingeri anterioare pentru exact aceleași argumente.</summary>
    public string? RejectionFor(string argsHash)
    {
        using var db = Open();
        return Command(db, null, "SELECT reason FROM approvals WHERE args_hash = $1 AND approved = 0 ORDER BY id DESC LIMIT 1",
            argsHash).ExecuteScalar() as string;
    }

    public ApprovalMetrics Metrics()
    {
        using var db = Open();
        using var reader = Command(db, null, "SELECT approved, wait_ms FROM approvals").ExecuteReader();
        var rows = new List<(bool Approved, long Wait)>();
        while (reader.Read()) rows.Add((reader.GetInt64(0) == 1, reader.GetInt64(1)));
        var waits = rows.Select(r => r.Wait / 1000.0).Order().ToList();
        var approved = rows.Count(r => r.Approved);
        return new ApprovalMetrics(approved, rows.Count - approved, rows.Count == 0 ? 0 : (double)(rows.Count - approved) / rows.Count,
            waits.Count == 0 ? 0 : waits[waits.Count / 2], waits.Count == 0 ? 0 : waits[^1]);
    }

    /// <summary>Rezervă video-ul înainte de upload; false dacă a mai fost încercat.</summary>
    public bool ReserveUpload(string sha256)
    {
        using var db = Open();
        return Execute(db, null, "INSERT OR IGNORE INTO uploads VALUES ($1, 'pending', NULL, $2)", sha256, Now()) == 1;
    }

    /// <summary>Upload-urile întrerupte, care așteaptă verificarea manuală în YouTube Studio.</summary>
    public IReadOnlyList<(string Sha256, string UpdatedAt)> UnknownUploads()
    {
        using var db = Open();
        using var reader = Command(db, null, "SELECT sha256, updated_at FROM uploads WHERE status = 'unknown' ORDER BY updated_at").ExecuteReader();
        var list = new List<(string, string)>();
        while (reader.Read()) list.Add((reader.GetString(0), reader.GetString(1)));
        return list;
    }

    /// <summary>Permite o nouă încercare după ce omul a verificat și a șters clipul blocat. Doar pentru starea „unknown”.</summary>
    public bool ResetUnknownUpload(string sha256)
    {
        using var db = Open();
        return Execute(db, null, "DELETE FROM uploads WHERE sha256 = $1 AND status = 'unknown'", sha256) == 1;
    }

    public void MarkUploadUnknown(string sha256)
    {
        using var db = Open();
        Execute(db, null, "UPDATE uploads SET status = 'unknown', updated_at = $2 WHERE sha256 = $1 AND status = 'pending'", sha256, Now());
    }

    /// <summary>Singurul loc care scrie istoricul: cere aprobare și o rezervare nefinalizată.</summary>
    public void CompleteUpload(string sha256, string videoId, string equipment)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var approved = Command(db, transaction,
            "SELECT approved FROM approvals WHERE sha256 = $1 ORDER BY id DESC LIMIT 1", sha256).ExecuteScalar() is 1L;
        if (!approved) throw new InvalidOperationException("Upload fără aprobare.");
        if (Execute(db, transaction, "UPDATE uploads SET status = 'done', video_id = $2, updated_at = $3 "
            + "WHERE sha256 = $1 AND status = 'pending'", sha256, videoId, Now()) != 1)
            throw new InvalidOperationException("Upload fără rezervare.");
        Execute(db, transaction, "INSERT INTO publish_history VALUES ($1, $2, $3)", videoId, equipment, Now());
        transaction.Commit();
    }

    public string? PublishedEquipment(string videoId)
    {
        using var db = Open();
        return Command(db, null, "SELECT equipment FROM publish_history WHERE video_id = $1", videoId).ExecuteScalar() as string;
    }

    /// <summary>False dacă video-ul era deja în calendar; intrarea existentă rămâne neschimbată.</summary>
    public bool AddToCalendar(CalendarEntry entry)
    {
        using var db = Open();
        return Execute(db, null, "INSERT OR IGNORE INTO calendar VALUES ($1, $2, $3, $4)",
            entry.VideoId, entry.Equipment, entry.ScheduledAt, entry.Sources) == 1;
    }

    public IReadOnlyList<CalendarEntry> Calendar()
    {
        using var db = Open();
        using var reader = Command(db, null, "SELECT video_id, equipment, scheduled_at, sources FROM calendar ORDER BY scheduled_at").ExecuteReader();
        var list = new List<CalendarEntry>();
        while (reader.Read())
            list.Add(new CalendarEntry(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        return list;
    }

    public void LogTask(string request, string outcome, int toolCalls)
    {
        using var db = Open();
        Execute(db, null, "INSERT INTO task_log (at, request, outcome, tool_calls) VALUES ($1, $2, $3, $4)", Now(), request, outcome, toolCalls);
    }

    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static int Execute(SqliteConnection db, SqliteTransaction? transaction, string sql, params object[] values)
    {
        using var command = Command(db, transaction, sql, values);
        return command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? transaction, string sql, params object[] values)
    {
        var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${i + 1}", values[i]);
        return command;
    }
}
