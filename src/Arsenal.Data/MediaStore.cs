using Microsoft.Data.Sqlite;

namespace Arsenal.Data;

/// <summary>Un material cu licența deja verificată. Atribuirea se face doar din aceste câmpuri.</summary>
public sealed record MediaRecord(
    string Id, string Equipment, string Title, string Author, string License, string LicenseUrl,
    string PageUrl, string FilePath, string Kind);

/// <summary>Catalogul de media și cache-ul răspunsurilor externe.</summary>
public sealed class MediaStore
{
    private readonly string _connection;

    public MediaStore(string path)
    {
        _connection = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var db = Open();
        Run(db, """
            CREATE TABLE IF NOT EXISTS media (id TEXT PRIMARY KEY, equipment TEXT NOT NULL, title TEXT NOT NULL,
                author TEXT NOT NULL, license TEXT NOT NULL, license_url TEXT NOT NULL, page_url TEXT NOT NULL,
                file_path TEXT NOT NULL, kind TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS cache (key TEXT PRIMARY KEY, stored_at INTEGER NOT NULL, body TEXT NOT NULL);
            """);
    }

    public void Save(MediaRecord m)
    {
        using var db = Open();
        Run(db, "INSERT OR REPLACE INTO media VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)",
            m.Id, m.Equipment, m.Title, m.Author, m.License, m.LicenseUrl, m.PageUrl, m.FilePath, m.Kind);
    }

    public MediaRecord? Find(string id) => Query("WHERE id = $1", id).FirstOrDefault();

    public IReadOnlyList<MediaRecord> ForEquipment(string equipment) => Query("WHERE equipment = $1 ORDER BY id", equipment);

    public string? ReadCache(string key, TimeSpan maxAge)
    {
        using var db = Open();
        using var command = Command(db, "SELECT body FROM cache WHERE key = $1 AND stored_at >= $2",
            key, DateTimeOffset.UtcNow.Subtract(maxAge).ToUnixTimeSeconds());
        return command.ExecuteScalar() as string;
    }

    public void WriteCache(string key, string body)
    {
        using var db = Open();
        Run(db, "INSERT OR REPLACE INTO cache VALUES ($1, $2, $3)", key, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), body);
    }

    private List<MediaRecord> Query(string where, params object[] values)
    {
        using var db = Open();
        using var command = Command(db, "SELECT * FROM media " + where, values);
        using var reader = command.ExecuteReader();
        var list = new List<MediaRecord>();
        while (reader.Read())
            list.Add(new MediaRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8)));
        return list;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static void Run(SqliteConnection db, string sql, params object[] values)
    {
        using var command = Command(db, sql, values);
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params object[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${i + 1}", values[i]);
        return command;
    }
}
