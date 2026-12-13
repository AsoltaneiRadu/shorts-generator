namespace Arsenal.Rag;

public sealed record FactSearchResult(IReadOnlyList<SearchHit> Hits, bool Reformulated);

/// <summary>Retrieval cu filtre pe metadate și o singură reformulare când rezultatul e slab.</summary>
public sealed class FactSearch(VectorIndex index, IReadOnlyList<Article> articles, float minScore)
{
    // Alese pe eval/rag-dev.json: întrebările bune au primul scor >= 0,665. Subiecte apropiate, dar
    // absente (Challenger 2: 0,681), trec de prag; pe ele le oprește Resolve.
    public const float DefaultMinScore = 0.70f;
    public const float IrrelevantBelow = 0.63f;

    /// <summary>Titlul articolului pentru un nume sau alias, sau null dacă nu e în corpus.</summary>
    public string? Resolve(string equipment)
    {
        var name = Key(equipment);
        if (name.Length == 0) return null;
        return (articles.FirstOrDefault(a => Key(a.Title) == name)
            ?? articles.FirstOrDefault(a => a.Aliases.Any(x => Key(x) == name))
            // „F-117” trebuie să găsească „Lockheed F-117 Nighthawk”, dar doar dacă potrivirea e unică.
            ?? Unique(articles.Where(a => a.Aliases.Append(a.Title).Any(x => Words(x).Contains(" " + Spaced(equipment) + " "))))
            // O variantă („T-34-85”, „M109A6”) duce la articolul echipamentului de bază, dacă e unic.
            ?? Unique(articles.Where(a => Designators(a).Any(d => name.StartsWith(d, StringComparison.Ordinal) && name != d)))
            // Un nume distinctiv („Gustav gun”) duce la articolul care îl are în titlu, dacă e unic.
            ?? Unique(articles.Where(a => Distinctive(equipment).Any(w => Words(a.Title).Contains($" {w} ")))))
            ?.Title;
    }

    /// <summary>Indicativele cu litere și cifre din titlu și aliasuri, de exemplu „t34” sau „m109”.</summary>
    private static IEnumerable<string> Designators(Article article) =>
        article.Aliases.Append(article.Title).SelectMany(n => n.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(Key).Where(k => k.Length >= 3 && k.Any(char.IsDigit) && k.Any(char.IsLetter));

    // Cuvinte prea generale ca să identifice un echipament.
    private static readonly HashSet<string> Generic =
        ["tank", "gun", "rifle", "aircraft", "plane", "jet", "fighter", "bomber", "helicopter", "ship", "submarine",
         "class", "battleship", "carbine", "howitzer", "system", "helmet", "the", "of"];

    private static IEnumerable<string> Distinctive(string equipment) =>
        Spaced(equipment).Split(' ').Where(w => w.Length >= 4 && !Generic.Contains(w) && !w.Any(char.IsDigit));

    /// <param name="equipment">Titlu deja rezolvat cu <see cref="Resolve"/>.</param>
    public FactSearchResult Search(string query, int topK, string? equipment = null, string? variant = null)
    {
        var hits = index.Search(query, topK, equipment, variant);
        if (hits.Count > 0 && hits[0].Score >= minScore) return new(hits, false);

        // Reformulare deterministă: numele intră în întrebare, iar filtrul de variantă se relaxează.
        var retry = string.Join(' ', new[] { equipment, variant, query }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (retry == query && variant is null) return new(hits, false);
        var second = index.Search(retry, topK, equipment);
        var better = second.Count > 0 && (hits.Count == 0 || second[0].Score > hits[0].Score);
        return new(better ? second : hits, better);
    }

    private static Article? Unique(IEnumerable<Article> found)
    {
        var list = found.Take(2).ToList();
        return list.Count == 1 ? list[0] : null;
    }

    private static string Key(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private static string Spaced(string text) =>
        string.Join(' ', new string([.. text.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    private static string Words(string text) => $" {Spaced(text)} ";
}
