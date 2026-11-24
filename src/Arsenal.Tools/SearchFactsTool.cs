using System.ComponentModel;
using Arsenal.Core;
using Arsenal.Rag;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools;

public sealed record FactHit(
    string ChunkId, string Equipment, string Variant, string Section, string Text, string Url, long RevisionId, double Score);

public sealed record FactHits(IReadOnlyList<FactHit> Hits, bool Reformulated);

public sealed class SearchFactsTool(FactSearch search, TaskContext context)
{
    private const int MaxQuery = 300;

    public AIFunction Create() => AIFunctionFactory.Create(Search, "search_military_facts");

    [Description("Searches the verified corpus about military equipment. Returns fragments with a chunkId to cite. "
        + "The corpus is in English, so the query must be in English.")]
    internal ToolResult<FactHits> Search(
        [Description("What to find, in English, for example 'combat weight' or 'why it was cancelled'.")] string query,
        [Description("Equipment name, for example 'M1 Abrams'. Omit to search everything.")] string? equipment = null,
        [Description("Exact variant, for example 'M1A2'. Use it when figures differ between variants.")] string? variant = null,
        [Description("How many fragments, from 1 to 5.")] int topK = 5)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > MaxQuery)
            return ToolResult<FactHits>.Fail("invalid_query", $"query trebuie să aibă între 1 și {MaxQuery} de caractere.");
        if (topK is < 1 or > 5)
            return ToolResult<FactHits>.Fail("invalid_top_k", "topK trebuie să fie între 1 și 5.");

        string? title = null;
        if (!string.IsNullOrWhiteSpace(equipment) && (title = search.Resolve(equipment)) is null)
        {
            context.MissingEquipment = equipment.Length <= 60 ? equipment : equipment[..60];
            return ToolResult<FactHits>.Fail("unknown_equipment", "Echipamentul nu este în corpus sau numele e ambiguu.");
        }

        var result = search.Search(query, topK, title, string.IsNullOrWhiteSpace(variant) ? null : variant.Trim());
        if (result.Hits.Count == 0 || result.Hits[0].Score < FactSearch.IrrelevantBelow)
            return ToolResult<FactHits>.Fail("no_results", "Niciun fragment suficient de relevant.");
        // Un nume corectat rezolvă problema; o căutare fără echipament, nu.
        if (title is not null) context.MissingEquipment = null;
        context.Retrieved(result.Hits.Select(h => h.Chunk.Id));
        return ToolResult<FactHits>.Ok(new FactHits(
            [.. result.Hits.Select(h => new FactHit(h.Chunk.Id, h.Chunk.Equipment, h.Chunk.Variant, h.Chunk.Section,
                h.Chunk.Text, h.Chunk.Url, h.Chunk.RevisionId, Math.Round(h.Score, 3)))],
            result.Reformulated));
    }
}
