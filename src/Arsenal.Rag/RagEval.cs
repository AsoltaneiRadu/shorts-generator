using System.Text.Json;

namespace Arsenal.Rag;

public sealed record RagQuestion(
    string Id, string Question, string Document, string? Variant, string Answer, string Evidence,
    bool Verified = false, string? VerifiedBy = null, string? Note = null);

public static class RagEval
{
    public static IReadOnlyList<RagQuestion> Load(string path) =>
        JsonSerializer.Deserialize<List<RagQuestion>>(File.ReadAllText(path), JsonSerializerOptions.Web) ?? [];

    /// <summary>Un rezultat e bun doar dacă vine din documentul așteptat și conține dovada.</summary>
    public static bool IsRelevant(RagQuestion question, Chunk chunk) =>
        chunk.Equipment == question.Document
        && Plain(chunk.Text).Contains(Plain(question.Evidence), StringComparison.OrdinalIgnoreCase);

    public static bool Found(RagQuestion question, IEnumerable<SearchHit> hits) =>
        hits.Any(h => IsRelevant(question, h.Chunk));

    // Wikipedia folosește spații nedespărțitoare și mai multe feluri de cratimă.
    private static string Plain(string text) =>
        string.Join(' ', text.Replace('‑', '-').Replace('–', '-').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
