using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools.Media;

/// <summary>Căutări externe gratuite, fără model.</summary>
internal static class MediaCommands
{
    public static (SearchMediaTool Media, CandidatesTool Candidates, MediaStore Store) Create(FactSearch facts)
    {
        var http = SafeHttp.Create();
        var store = new MediaStore("data/media.db");
        var memory = new MemoryStore("data/memory.db");
        var articles = WikipediaIngestor.LoadArticles(RagCommands.Articles);
        return (new SearchMediaTool(http, store, facts, articles, "data/media"),
            new CandidatesTool(http, store, articles, () => [.. memory.Published().Select(p => p.Equipment)], () => DateOnly.FromDateTime(DateTime.Today)), store);
    }

    public static async Task<int> SearchAsync(string equipment)
    {
        var (embedder, facts) = RagCommands.Open();
        using var _ = embedder;
        var (media, _, store) = Create(facts);
        var result = await media.SearchAsync(equipment);
        Console.WriteLine(result.ErrorCode is null ? $"{result.Data!.Count} materiale" : $"{result.ErrorCode}: {result.Message}");
        if (facts.Resolve(equipment) is { } title) Console.WriteLine(SearchMediaTool.Attribution(store.ForEquipment(title)));
        return result.ErrorCode is null ? 0 : 1;
    }

    public static async Task<int> CandidatesAsync(string start, int days)
    {
        var (embedder, facts) = RagCommands.Open();
        using var _ = embedder;
        var result = await Create(facts).Candidates.GetAsync(start, days);
        if (result.Data is null)
        {
            Console.WriteLine($"{result.ErrorCode}: {result.Message}");
            return 1;
        }
        foreach (var a in result.Data.Anniversaries) Console.WriteLine($"{a.Date} {a.Year} {a.Equipment} [{a.MatchedBy}] {a.Event}");
        Console.WriteLine("Nefolosite: " + string.Join(", ", result.Data.UnusedTopics));
        return 0;
    }
}
