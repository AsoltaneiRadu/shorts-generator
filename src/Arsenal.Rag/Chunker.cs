using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Arsenal.Rag;

/// <summary>Fragmente pe secțiuni; specificațiile rămân un fragment întreg.</summary>
public static partial class Chunker
{
    public const int MaxChars = 1200;
    private const int MinChars = 40;

    public static IReadOnlyList<Chunk> Split(Article article)
    {
        var chunks = new List<Chunk>();
        if (article.Specs.Count > 0)
            Add("Specifications (infobox)", Chunk.UnknownVariant,
                string.Join('\n', article.Specs.Select(s => $"{s.Name}: {s.Value}")));

        var path = new List<(int Level, string Title)>();
        var body = new StringBuilder();
        foreach (var line in article.Text.Split('\n'))
        {
            var heading = Heading().Match(line.Trim());
            if (!heading.Success)
            {
                body.AppendLine(line);
                continue;
            }
            Flush();
            var level = heading.Groups[1].Length;
            path.RemoveAll(p => p.Level >= level);
            path.Add((level, heading.Groups[2].Value));
        }
        Flush();
        return chunks;

        void Flush()
        {
            var text = body.ToString().Trim();
            body.Clear();
            if (text.Length < MinChars || path.Any(p => Excluded().IsMatch(p.Title))) return;
            var section = path.Count == 0 ? "Introduction" : string.Join(" > ", path.Select(p => p.Title));
            // Doar un subtitlu aflat sub „Variants” numește sigur o variantă; altfel nu ghicim.
            var variants = path.FindIndex(p => VariantSection().IsMatch(p.Title));
            var variant = variants >= 0 && variants + 1 < path.Count ? path[variants + 1].Title : Chunk.UnknownVariant;
            foreach (var part in Parts(text)) Add(section, variant, part);
        }

        void Add(string section, string variant, string text)
        {
            var key = $"{article.Title}|{article.RevisionId}|{section}|{chunks.Count}|{text}";
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12];
            chunks.Add(new Chunk(id, article.Title, variant, section, text, article.Url, article.RevisionId));
        }
    }

    /// <summary>Grupează propoziții întregi până la limită.</summary>
    internal static IEnumerable<string> Parts(string text)
    {
        var current = new StringBuilder();
        foreach (var sentence in Sentence().Split(text).Select(s => s.Trim()).Where(s => s.Length > 0))
        {
            if (current.Length > 0 && current.Length + sentence.Length + 1 > MaxChars)
            {
                yield return current.ToString();
                current.Clear();
            }
            if (current.Length > 0) current.Append(' ');
            current.Append(sentence);
        }
        if (current.Length > 0) yield return current.ToString();
    }

    [GeneratedRegex("^(={2,6}) (.+?) ={2,6}$")]
    private static partial Regex Heading();
    [GeneratedRegex(@"\bvariants?\b", RegexOptions.IgnoreCase)]
    private static partial Regex VariantSection();
    // Anexe, plus ce e în afara domeniului: conflicte actuale și tactici.
    [GeneratedRegex("^(See also|References?|Notes|Bibliography|Further reading|External links|Citations|Sources|"
        + "(In )?popular culture|Operators)$|Russo-Ukrainian|invasion of Ukraine|Yemen|Gaza|Doctrine|Tactics",
        RegexOptions.IgnoreCase)]
    private static partial Regex Excluded();
    [GeneratedRegex(@"(?<=[.!?][""”')]?)\s+(?=[A-Z0-9""“(])|\n+")]
    private static partial Regex Sentence();
}
