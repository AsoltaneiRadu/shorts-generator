using System.Text.RegularExpressions;

namespace Arsenal.Rag;

/// <summary>Specificațiile din wikitext; portat din armory/wiki.py.</summary>
public static partial class InfoboxParser
{
    private static readonly string[] Flags =
        ["flag", "flagcountry", "flagicon", "flag icon", "flagu", "army", "air force", "navy"];
    private static readonly string[] Lists =
        ["plainlist", "ubl", "unbulleted list", "hlist", "flatlist", "plain list", "tree list"];
    private static readonly string[] Empty = ["efn", "sfn", "refn", "citation needed", "cn", "nbsp", "tree list/end"];

    public static IReadOnlyList<SpecField> Parse(string wikitext)
    {
        var fields = new List<SpecField>();
        var seen = new HashSet<SpecField>();
        // Infobox-urile de vas sunt mai multe șabloane separate, între care stă {{Infobox ship begin}}.
        foreach (Match start in TemplateStart().Matches(wikitext))
        {
            var block = Balanced(wikitext, start.Index);
            foreach (var part in SplitTopLevel(block).Skip(1))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var name = part[..eq].Trim().Replace('_', ' ');
                var value = Clean(part[(eq + 1)..]);
                var field = new SpecField(name, value);
                if (value.Length is > 0 and < 600 && !Skipped().IsMatch(name) && seen.Add(field))
                    fields.Add(field);
            }
        }
        return fields;
    }

    // Conținutul șablonului, fără acoladele exterioare.
    private static string Balanced(string text, int start)
    {
        var depth = 0;
        for (var i = start; i < text.Length - 1; i++)
        {
            if (text.AsSpan(i).StartsWith("{{")) { depth++; i++; }
            else if (text.AsSpan(i).StartsWith("}}") && --depth == 0) return text[(start + 2)..i];
            else if (text.AsSpan(i).StartsWith("}}")) i++;
        }
        return text[(start + 2)..];
    }

    // Împarte după „|” doar în afara [[ ]] și {{ }}.
    private static List<string> SplitTopLevel(string block)
    {
        var parts = new List<string>();
        var (depth, from) = (0, 0);
        for (var i = 0; i < block.Length; i++)
        {
            var two = i + 1 < block.Length ? block.AsSpan(i, 2) : default;
            if (two is "{{" or "[[") { depth++; i++; }
            else if (two is "}}" or "]]") { depth--; i++; }
            else if (block[i] == '|' && depth == 0)
            {
                parts.Add(block[from..i]);
                from = i + 1;
            }
        }
        parts.Add(block[from..]);
        return parts;
    }

    private static string Clean(string value)
    {
        value = Comment().Replace(value, "");
        value = Reference().Replace(value, "");
        value = LineBreak().Replace(value, ", ");
        value = Tag().Replace(value, "");
        value = Link().Replace(value, "$1");
        for (var i = 0; i < 5; i++)
            value = InnerTemplate().Replace(value, m => Template(m.Groups[1].Value));
        value = ExternalLink().Replace(value, "$1");
        value = Quotes().Replace(value, "").Replace("&nbsp;", " ").Replace("&ndash;", "–");
        value = Bullet().Replace(value, ", ");
        return Spaces().Replace(value, " ").Trim(' ', ',', ';');
    }

    private static string Template(string body)
    {
        var args = body.Split('|').Select(a => a.Trim()).ToArray();
        var name = args[0].ToLowerInvariant();
        var positional = args.Skip(1).Where(a => !a.Contains('=')).ToArray();
        if (name is "convert" or "cvt")
            return positional.Length >= 4 && positional[1].ToLowerInvariant() is "-" or "–" or "to" or "and" or "x" or "by"
                ? $"{positional[0]}-{positional[2]} {positional[3]}"
                : string.Join(' ', positional.Take(2));
        if (Flags.Contains(name)) return positional.FirstOrDefault() ?? "";
        if (Lists.Contains(name)) return string.Join(", ", positional);
        if (name.StartsWith("start date") || name.StartsWith("end date")) return string.Join('-', positional.Take(3));
        if (name.StartsWith("cite") || Empty.Contains(name)) return "";
        return string.Join(' ', positional);
    }

    [GeneratedRegex(@"\{\{\s*(?:Infobox|Aircraft specs|Ship characteristics)", RegexOptions.IgnoreCase)]
    private static partial Regex TemplateStart();
    [GeneratedRegex(@"image|caption|^alt$|logo|upright|^size$|module|native.name|sortkey|coordinates|^ref$|prime units|more general|genhide", RegexOptions.IgnoreCase)]
    private static partial Regex Skipped();
    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();
    [GeneratedRegex(@"<ref[^>]*/>|<ref[^>]*>.*?</ref>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Reference();
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();
    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();
    [GeneratedRegex(@"\[\[(?:[^|\]]*\|)?([^\]]*)\]\]")]
    private static partial Regex Link();
    [GeneratedRegex(@"\{\{([^{}]*)\}\}")]
    private static partial Regex InnerTemplate();
    [GeneratedRegex(@"\[https?://\S+ ([^\]]*)\]")]
    private static partial Regex ExternalLink();
    [GeneratedRegex("'{2,}")]
    private static partial Regex Quotes();
    [GeneratedRegex(@"\n\s*\*+\s*")]
    private static partial Regex Bullet();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
