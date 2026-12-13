using System.Text.RegularExpressions;

namespace Arsenal.Rag;

/// <summary>Notare programatică a unui răspuns față de răspunsul așteptat. Nu judecă formularea, doar conținutul cheie.</summary>
public static partial class AnswerCheck
{
    private static readonly HashSet<string> Stop = ["the", "and", "with", "its", "from", "for", "was", "has", "had", "listed", "main"];

    /// <summary>Răspuns cu cifre: toate cifrele trebuie să apară. Răspuns text: cel puțin 60% din cuvintele cheie.</summary>
    public static bool IsCorrect(string expected, string reply)
    {
        var numbers = Numbers(expected);
        if (numbers.Count > 0) return numbers.All(Numbers(reply).Contains);
        var words = Words(expected);
        if (words.Count == 0) return false;
        var have = Words(reply);
        return words.Count(have.Contains) >= Math.Ceiling(words.Count * 0.6);
    }

    /// <summary>Citarea e bună dacă măcar un chunkId din răspuns aparține documentului așteptat.</summary>
    public static bool CitesDocument(string reply, string document, IReadOnlyDictionary<string, Chunk> chunks) =>
        ChunkId().Matches(reply).Any(m => chunks.TryGetValue(m.Value, out var c) && c.Equipment == document);

    // Răspunsurile scriu uneori numerele mici în litere („eight engines”).
    private static readonly string[] Spelled =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    private static HashSet<string> Numbers(string text)
    {
        var found = Number().Matches(text).Select(m => m.Value.Replace(",", "").TrimEnd('.')).ToHashSet();
        foreach (Match word in Word().Matches(text.ToLowerInvariant()))
            if (Array.IndexOf(Spelled, word.Value) is var n and >= 0) found.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return found;
    }

    private static HashSet<string> Words(string text) =>
        [.. Word().Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 3 && !Stop.Contains(w))];

    [GeneratedRegex(@"\d[\d,]*(?:\.\d+)?")]
    private static partial Regex Number();
    [GeneratedRegex(@"[\p{L}\p{N}/-]+")]
    private static partial Regex Word();
    [GeneratedRegex(@"\b[0-9a-f]{12}\b")]
    private static partial Regex ChunkId();
}
