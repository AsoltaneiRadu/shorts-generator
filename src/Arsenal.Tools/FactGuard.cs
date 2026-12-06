using System.Globalization;
using System.Text.RegularExpressions;
using Arsenal.Rag;
using Arsenal.Tools.Rendering;

namespace Arsenal.Tools;

/// <summary>
/// Verificare deterministă înainte de randare: fiecare cifră are o afirmație, iar valoarea, unitatea și
/// varianta se regăsesc în fragmentul citat. Nu verifică sensul propoziției, doar cifrele.
/// </summary>
public sealed partial class FactGuard(IReadOnlyDictionary<string, Chunk> chunks, IReadOnlyCollection<string> names, Func<string, string?> resolve)
{
    private const int UnitWindow = 24;

    // Unități cu același sens. „ton” singur e ambiguu (metrică, scurtă, lungă), deci e o clasă aparte.
    private static readonly string[][] Units =
    [
        ["t", "tonne", "tonnes", "metric ton", "metric tons"], ["ST", "short ton", "short tons"], ["long ton", "long tons"], ["ton", "tons"],
        ["kg", "kilogram", "kilograms"], ["lb", "lbs", "pound", "pounds"],
        ["m", "metre", "metres", "meter", "meters"], ["km", "kilometre", "kilometres", "kilometer", "kilometers"],
        ["cm", "centimetres", "centimeters"], ["mm", "millimetres", "millimeters"], ["ft", "foot", "feet"], ["in", "inch", "inches"],
        ["m2", "m²", "sq m", "square metre", "square metres", "square meter", "square meters"], ["sq ft", "ft2", "ft²", "square feet", "square foot"],
        ["mi", "mile", "miles"], ["nmi", "nautical miles"], ["km/h", "kmh", "kph"], ["mph", "miles per hour"], ["kn", "kts", "knots"],
        ["lbf", "pounds-force", "pound-force", "pounds of thrust", "pounds of force"], ["kN"], ["hp", "horsepower"], ["shp", "shaft horsepower"], ["kW"], ["Mach"], ["round", "rounds"], ["second", "seconds", "s"],
        ["minute", "minutes", "min"], ["hour", "hours"], ["%", "percent"]
    ];

    /// <summary>Echipamentul cel mai citat; acesta intră în istoric după upload.</summary>
    public string? Equipment(Scenario scenario) =>
        scenario.Scenes.SelectMany(s => (s.ChunkIds ?? []).Concat((s.Claims ?? []).Select(c => c.ChunkId)))
            .Where(id => id is not null && chunks.ContainsKey(id)).GroupBy(id => chunks[id].Equipment)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    /// <summary>Problemele găsite; lista goală înseamnă că randarea poate începe.</summary>
    public IReadOnlyList<string> Check(Scenario scenario, IReadOnlySet<string> retrieved)
    {
        var problems = new List<string>();
        // Hook-ul apare peste prima scenă, deci folosește sursele ei.
        for (var i = 0; i < scenario.Scenes.Count; i++)
        {
            var scene = scenario.Scenes[i];
            var where = $"scene {i + 1}";
            var texts = new List<(string Text, string? Unit, string? Equipment)> { (scene.Text, null, null) };
            if (i == 0) texts.Add(($"{scenario.HookSmall} {scenario.HookBig}", null, null));
            if (scene.Graphic is { } g) texts.AddRange(GraphicTexts(g));
            var visible = string.Join(" ", texts.Select(t => t.Text));
            var claims = scene.Claims ?? [];

            foreach (var id in (scene.ChunkIds ?? []).Concat(claims.Select(c => c.ChunkId)).Distinct())
                if (id is null || !chunks.ContainsKey(id) || !retrieved.Contains(id))
                    problems.Add($"{where}: chunkId '{id}' was not returned by search_military_facts");

            foreach (var (text, unit, equipment) in texts)
                foreach (var number in Numbers(text))
                {
                    var shown = unit ?? number.Unit;
                    var matching = claims.Where(c => Same(c.Value, number.Value)).ToList();
                    if (matching.Count == 0)
                    {
                        problems.Add($"{where}: figure {number.Raw} has no claim");
                        continue;
                    }
                    var reasons = matching.Select(c => Reject(c, number.Value, shown, visible, equipment, retrieved)).ToList();
                    if (reasons.All(r => r is not null)) problems.Add($"{where}: figure {number.Raw}: {reasons[0]}");
                }
        }
        return [.. problems.Distinct()];
    }

    private string? Reject(FactClaim claim, decimal value, string? shownUnit, string visible, string? equipmentName, IReadOnlySet<string> retrieved)
    {
        if (claim.ChunkId is null || !chunks.TryGetValue(claim.ChunkId, out var chunk) || !retrieved.Contains(claim.ChunkId))
            return "unknown chunkId";
        if (!string.IsNullOrEmpty(shownUnit) && Class(shownUnit) != Class(claim.Unit ?? ""))
            return $"shown unit '{shownUnit}' differs from claimed unit '{claim.Unit}'";
        if (equipmentName is not null && resolve(equipmentName) is { } title && title != chunk.Equipment)
            return $"source is about {chunk.Equipment}, not {title}";

        string? reason = "value is not in the cited fragment";
        foreach (Match match in Number().Matches(chunk.Text))
        {
            if (Parse(match.Value) != value) continue;
            reason = RejectOccurrence(claim, chunk, match, visible);
            if (reason is null) return null;
        }
        return reason;
    }

    private static string? RejectOccurrence(FactClaim claim, Chunk chunk, Match match, string visible)
    {
        var text = chunk.Text;
        var lineStart = text.LastIndexOf('\n', match.Index) + 1;
        var lineEnd = text.IndexOf('\n', match.Index) is var e && e < 0 ? text.Length : e;
        var before = text[lineStart..match.Index];
        var after = text[(match.Index + match.Length)..lineEnd];

        // „Mach 3”: unitatea stă înaintea cifrei, iar ce urmează e alt cuvânt.
        var mach = before.TrimEnd().EndsWith("Mach", StringComparison.OrdinalIgnoreCase);
        if (mach && Class(claim.Unit ?? "") != "mach") return $"fragment says 'Mach', not '{claim.Unit}'";
        if (!mach && !string.IsNullOrWhiteSpace(claim.Unit))
        {
            // Unitatea stă după cifră („188 t”) sau în numele câmpului („empty weight lb: 67500”).
            var next = after[..Math.Min(UnitWindow, after.Length)];
            if (NextUnit(next) is { } found) { if (Class(found) != Class(claim.Unit)) return $"fragment says '{found}', not '{claim.Unit}'"; }
            else if (!Synonyms(claim.Unit).Any(u => HasTerm(before.Split(':')[0], u)))
                return $"unit '{claim.Unit}' does not follow the value in the fragment";
        }

        if (RequiredVariant(chunk, before, after) is { } variant)
        {
            if (string.IsNullOrWhiteSpace(claim.Variant)) return $"the value belongs to variant {variant}; name it in claim.variant";
            if (Key(claim.Variant) != Key(variant)) return $"the value belongs to variant {variant}, not {claim.Variant}";
            if (!HasTerm(visible, variant)) return $"the viewer must see the variant {variant} on screen in this scene";
        }
        return null;
    }

    private static string? RequiredVariant(Chunk chunk, string before, string after)
    {
        // „6.37 lb (M16A1)”: indicativul stă între paranteze, imediat după valoare.
        var bracket = BracketVariant().Match(after[..Math.Min(40, after.Length)]);
        if (bracket.Success) return bracket.Groups[1].Value;
        // „mass: M1: 60 ST M1A1: 63 ST”: ultima etichetă cu cifre, după numele câmpului.
        var colon = before.IndexOf(':');
        if (colon >= 0)
        {
            var labels = LabelVariant().Matches(before[(colon + 1)..]);
            if (labels.Count > 0) return labels[^1].Groups[1].Value.Trim();
        }
        return chunk.Variant != Chunk.UnknownVariant && chunk.Variant.Any(char.IsDigit) ? chunk.Variant.Split('(')[0].Trim() : null;
    }

    private static IEnumerable<(string, string?, string?)> GraphicTexts(GraphicSpec g)
    {
        foreach (var t in new[] { g.Kicker, g.Title, g.Name }.Concat(g.Facts ?? []).OfType<string>()) yield return (t, null, null);
        foreach (var r in g.Rows ?? [])
        {
            yield return (r.Label, null, null);
            yield return (r.Value, string.IsNullOrWhiteSpace(r.Unit) ? null : r.Unit, null);
        }
        foreach (var x in g.Items ?? [])
        {
            yield return (x.Name, null, null);
            yield return (x.Value, string.IsNullOrWhiteSpace(g.Unit) ? null : g.Unit, x.Name);
        }
        foreach (var v in g.Events ?? []) yield return ($"{v.Year} {v.Text}", null, null);
        if (g.LengthM is { } length) yield return (length.ToString(CultureInfo.InvariantCulture), "m", g.Name);
    }

    private IEnumerable<(string Raw, decimal Value, string? Unit)> Numbers(string text)
    {
        // Numele („Leopard 2”, „SR-71”, „M1A2”) nu sunt cifre de verificat.
        foreach (var name in names.Where(n => n.Any(char.IsDigit)).OrderByDescending(n => n.Length))
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", " ", RegexOptions.IgnoreCase);
        text = Designator().Replace(text, " ");
        foreach (Match match in Number().Matches(text))
            if (Parse(match.Value) is { } value)
            {
                var after = text[(match.Index + match.Length)..];
                var mach = text[..match.Index].TrimEnd().EndsWith("Mach", StringComparison.OrdinalIgnoreCase);
                // „1970s” este un deceniu, nu secunde; anul rămâne de verificat, fără unitate.
                if (Decade().IsMatch(match.Value + after[..Math.Min(2, after.Length)])) { yield return (match.Value, value, null); continue; }
                yield return (match.Value, value, mach ? "Mach" : NextUnit(after));
            }
    }

    // Unitatea lipită sau imediat după cifră; cea mai lungă potrivire („miles per hour”, nu „miles”).
    private static string? NextUnit(string after)
    {
        var rest = after.TrimStart(' ', ' ', '-');
        return Units.SelectMany(u => u).Where(u => rest.StartsWith(u, CaseSensitive(u) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)
                && (rest.Length == u.Length || !char.IsLetterOrDigit(rest[u.Length]) && !(rest[u.Length] == '/' && char.IsLetter(rest.ElementAtOrDefault(u.Length + 1)))))
            // „in” urmat de un cuvânt este prepoziție, nu inci.
            .Where(u => u != "in" || !Preposition().IsMatch(rest))
            .OrderByDescending(u => u.Length).FirstOrDefault();
    }

    private static bool CaseSensitive(string unit) => unit.Length <= 2;

    private static string[] Synonyms(string unit) =>
        Units.FirstOrDefault(g => g.Any(u => u.Equals(unit.Trim(), CaseSensitive(u) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))
            ?? [unit.Trim()];

    private static string Class(string unit) => Synonyms(unit)[0].ToLowerInvariant();

    private static bool Same(string? text, decimal value) => text is not null && Number().Match(text) is { Success: true } m && Parse(m.Value) == value;

    private static decimal? Parse(string text) =>
        decimal.TryParse(text.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string Key(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static bool HasTerm(string text, string term) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(term)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase);

    [GeneratedRegex(@"(?<![\p{L}\p{N}.,-])\d+(?:,\d{3})*(?:\.\d+)?(?![\p{N}])")]
    private static partial Regex Number();
    // Litere urmate de cifre, cu sau fără cratimă (M1A2, SR-71, T-34-85), și cifre urmate de literă mare și cifre (2A7V).
    [GeneratedRegex(@"\b[A-Za-z]+-?\d+[A-Za-z0-9]*(?:-\d+[A-Za-z]*)*\b|\b\d+[A-Z]\d*[A-Z0-9+]*\b")]
    private static partial Regex Designator();
    [GeneratedRegex(@"^\d{4}s(?![\p{L}\p{N}])")]
    private static partial Regex Decade();
    [GeneratedRegex(@"^in\s+[\p{L}\p{N}]")]
    private static partial Regex Preposition();
    [GeneratedRegex(@"^[^()\d]{0,12}\(((?=[^)]*\d)(?=[^)]*[A-Z])[A-Za-z0-9-]{2,20})\b")]
    private static partial Regex BracketVariant();
    [GeneratedRegex(@"((?:[A-Z]+-?\d|\d[A-Z])[A-Za-z0-9/+-]*(?: (?:SA|SEPv\d|SEP|HC|HA))?)\s*:")]
    private static partial Regex LabelVariant();
}
