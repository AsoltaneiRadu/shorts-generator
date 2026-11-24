using System.Net;
using System.Text.RegularExpressions;

namespace Arsenal.Tools.Media;

/// <summary>Regulile de acceptare; portate din armory/images.py, cu licențe mai stricte.</summary>
public static partial class MediaRules
{
    public const int MinSide = 900;

    /// <summary>
    /// Domeniu public, CC0 și CC BY. CC BY-SA este respins: un montaj ar trebui publicat sub aceeași licență.
    /// Orice altceva, inclusiv necunoscut, este respins.
    /// </summary>
    public static bool LicenseAllowed(string code, string shortName, string restrictions) =>
        AllowedCode().IsMatch(code.Trim())
        && AllowedName().IsMatch(shortName.Trim())
        && string.IsNullOrWhiteSpace(restrictions);

    /// <summary>CC BY cere un autor; fără el nu putem atribui corect.</summary>
    public static bool AuthorAllowed(string code, string author) =>
        !code.StartsWith("cc-by", StringComparison.OrdinalIgnoreCase)
        || (author.Length > 0 && !author.Contains("unknown", StringComparison.OrdinalIgnoreCase));

    public static bool ContentAllowed(string title, string description, string categories) =>
        !Sensitive().IsMatch($"{title} {description} {categories}")
        && !Event().IsMatch($"{title} {description}")
        && !NotPhoto().IsMatch(title)
        && !Restricted().IsMatch($"{title} {description} {categories}");

    public static bool EventAllowed(string text) => !Sensitive().IsMatch(text);

    /// <summary>Textul numește echipamentul: un nume întreg sau un indicativ sigur, ca „SR-71”.</summary>
    public static bool Relevant(IEnumerable<string> names, string text)
    {
        foreach (var name in names)
        {
            var words = name.Split([' ', '–', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && words.All(w => HasTerm(text, w))) return true;
            if (words.Where(IsDesignator).Any(w => HasTerm(text, w))) return true;
        }
        return false;
    }

    /// <summary>Cel mai scurt nume util pentru căutare.</summary>
    public static string SearchName(IReadOnlyList<string> names) =>
        names.OrderBy(n => n.Length).First().Replace('–', ' ');

    // „M1” singur e ambiguu (Abrams, Garand), deci cerem cratimă și cifră: F-117, SR-71, AK-47.
    private static bool IsDesignator(string word) =>
        word.Contains('-') && word.Any(char.IsDigit) && word.Any(char.IsLetter) && word.Length >= 4 && !word.EndsWith("class");

    // Cratimele sunt opționale („SR-71” = „SR 71”), dar „T-34” nu se potrivește cu „PART-34”.
    private static bool HasTerm(string text, string word)
    {
        var letters = word.Where(char.IsLetterOrDigit).Select(c => Regex.Escape(c.ToString()));
        return Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){string.Join(@"[\s_-]?", letters)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase);
    }

    public static string Clean(string html) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(Hidden().Replace(html, ""), " ")), " ").Trim();

    /// <summary>Extensia reală, după conținut. Doar JPEG: pe Commons, PNG înseamnă mai ales scheme și documente.</summary>
    public static string? ImageExtension(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg" : null;

    [GeneratedRegex(@"^(pd|pd-[a-z0-9-]+|cc0|cc-zero|cc-by-[1-4]\.[05]([a-z-]{0,6}))$", RegexOptions.IgnoreCase)]
    private static partial Regex AllowedCode();
    [GeneratedRegex(@"^(public domain|pd\b.*|cc0\b.*|cc by [1-4]\.[05]( [a-z]{2,6})?)$", RegexOptions.IgnoreCase)]
    private static partial Regex AllowedName();
    [GeneratedRegex(@"\b(dead|deaths?|died|killed|kills?|killing|corpse|bod(y|ies)|casualt\w*|wounded|injur\w*|blood|gore|execut\w*|"
        + @"massacre|atrocit\w*|war crimes?|prisoners?|pow|captured|hostages?|funeral|grave|nsfw|destroyed|wreck\w*|debris|crash\w*|"
        + @"burning|air ?strikes?|combat footage|ukrain\w*|russian? (invasion|war)|gaza|israel\w*|hamas|hezbollah|syria\w*|isis|"
        + @"taliban|luhansk|donetsk|donbas|crimea|terroris\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Sensitive();
    [GeneratedRegex(@"\b(veterans?|visits?|visited|ceremony|reunion|speaks?|speech|meeting|award|portrait|conference|briefing|"
        + @"interview|lecture|retirement|memorial|band|concert|choir|holiday|festival|fundraiser)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Event();
    [GeneratedRegex(@"\b(letter|document|diagram|drawing|blueprint|schematic|map|logo|patch|insignia|emblem|badge|chart|poster|stamp|"
        + @"coin|model kit|scale model|toy|lego|render|cgi|illustration|painting|manual|page|nobg)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotPhoto();
    // Documente tehnice sau clasificate, chiar dacă sunt marcate ca domeniu public.
    [GeneratedRegex(@"\b(declassified|classified|top secret|secret|noforn|special armou?r|cutaway|cross[ -]section)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Restricted();
    [GeneratedRegex(@"<(\w+)[^>]*display:\s*none[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();
    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
