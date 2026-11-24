using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Arsenal.Rag;

public interface IEmbedder
{
    /// <summary>Include versiunea: alt model înseamnă alți vectori.</summary>
    string ModelId { get; }
    float[] EmbedPassage(string text);
    float[] EmbedQuery(string text);
}

public sealed record SearchHit(Chunk Chunk, float Score);

/// <summary>Vectori în SQLite, căutare exactă prin cosinus în memorie.</summary>
public sealed class VectorIndex
{
    // Un fragment lung (specificațiile) primește mai mulți vectori; contează cel mai apropiat.
    private const int WindowChars = 1200;

    private readonly string _connection;
    private readonly IEmbedder _embedder;
    private List<(Chunk Chunk, float[][] Vectors)> _items = [];

    public VectorIndex(string path, IEmbedder embedder)
    {
        (_connection, _embedder) = (new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString(), embedder);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var db = Open();
        using var create = db.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS vectors (hash TEXT NOT NULL, model TEXT NOT NULL, "
            + "vector BLOB NOT NULL, PRIMARY KEY (hash, model))";
        create.ExecuteNonQuery();
    }

    /// <summary>Încarcă fragmentele; calculează doar vectorii care lipsesc. Întoarce câți a calculat.</summary>
    public int Build(IReadOnlyList<Chunk> chunks, Action<int, int>? progress = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var (items, computed) = (new List<(Chunk, float[][])>(chunks.Count), 0);
        foreach (var chunk in chunks)
        {
            var vectors = Windows(chunk).Select(text =>
            {
                var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                if (Read(db, transaction, hash) is { } known) return known;
                var vector = Normalize(_embedder.EmbedPassage(text));
                Write(db, transaction, hash, vector);
                computed++;
                return vector;
            }).ToArray();
            items.Add((chunk, vectors));
            progress?.Invoke(items.Count, chunks.Count);
        }
        transaction.Commit();
        _items = items;
        return computed;
    }

    public IReadOnlyList<SearchHit> Search(string query, int topK, string? equipment = null, string? variant = null)
    {
        var vector = Normalize(_embedder.EmbedQuery(query));
        return [.. _items
            .Where(i => equipment is null || i.Chunk.Equipment.Equals(equipment, StringComparison.OrdinalIgnoreCase))
            .Where(i => variant is null || Mentions(i.Chunk.Variant, variant) || Mentions(i.Chunk.Text, variant))
            .Select(i => new SearchHit(i.Chunk, i.Vectors.Max(v => Dot(v, vector))))
            .OrderByDescending(h => h.Score).ThenBy(h => h.Chunk.Id, StringComparer.Ordinal)
            .Take(topK)];
    }

    // Specificațiile listează toate variantele la un loc, deci filtrul acceptă și o mențiune în text,
    // dar ca termen întreg: „M1” nu se potrivește cu „M1A2”.
    private static bool Mentions(string text, string variant)
    {
        for (var at = text.IndexOf(variant, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = text.IndexOf(variant, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + variant.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
                return true;
        }
        return false;
    }

    // Titlul și secțiunea dau context unui fragment care spune doar „it”.
    private static IEnumerable<string> Windows(Chunk chunk)
    {
        for (var from = 0; from < chunk.Text.Length; from += WindowChars)
            yield return $"{chunk.Equipment}. {chunk.Section}. "
                + chunk.Text.Substring(from, Math.Min(WindowChars, chunk.Text.Length - from));
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private float[]? Read(SqliteConnection db, SqliteTransaction transaction, string hash)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT vector FROM vectors WHERE hash = $hash AND model = $model";
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$model", _embedder.ModelId);
        return command.ExecuteScalar() is byte[] bytes ? MemoryMarshal.Cast<byte, float>(bytes).ToArray() : null;
    }

    private void Write(SqliteConnection db, SqliteTransaction transaction, string hash, float[] vector)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO vectors (hash, model, vector) VALUES ($hash, $model, $vector)";
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$model", _embedder.ModelId);
        command.Parameters.AddWithValue("$vector", MemoryMarshal.AsBytes(vector.AsSpan()).ToArray());
        command.ExecuteNonQuery();
    }

    private static float[] Normalize(float[] vector)
    {
        var length = MathF.Sqrt(Dot(vector, vector));
        return length == 0 ? vector : [.. vector.Select(x => x / length)];
    }

    private static float Dot(float[] a, float[] b)
    {
        var sum = 0f;
        for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }
}
