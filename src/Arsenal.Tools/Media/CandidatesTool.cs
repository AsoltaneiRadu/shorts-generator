using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools.Media;

public sealed record Anniversary(string Equipment, string Date, int Year, string Event, string MatchedBy);

public sealed record Candidates(IReadOnlyList<Anniversary> Anniversaries, IReadOnlyList<string> UnusedTopics);

/// <summary>Aniversări legate de echipamente din corpus și subiecte încă nefolosite.</summary>
public sealed class CandidatesTool(
    SafeHttp http, MediaStore store, IReadOnlyList<Article> articles, Func<IReadOnlyCollection<string>> published, Func<DateOnly> today)
{
    private const int MaxJsonBytes = 10_000_000;
    private const int MaxTopics = 8;
    private static readonly TimeSpan CacheAge = TimeSpan.FromDays(30);

    public AIFunction Create() => AIFunctionFactory.Create(GetAsync, "get_military_candidates");

    [Description("Topic candidates: anniversaries matched to equipment in the corpus, and topics not published yet. "
        + "Anniversaries may be empty; then choose an unused topic instead of forcing a link.")]
    internal async Task<ToolResult<Candidates>> GetAsync(
        [Description("First day, yyyy-MM-dd. Omit for today.")] string? startDate = null,
        [Description("How many days, from 1 to 7.")] int days = 1,
        CancellationToken cancellationToken = default)
    {
        if (days is < 1 or > 7) return ToolResult<Candidates>.Fail("invalid_days", "days trebuie să fie între 1 și 7.");
        var start = today();
        if (!string.IsNullOrWhiteSpace(startDate)
            && !DateOnly.TryParseExact(startDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
            return ToolResult<Candidates>.Fail("invalid_date", "startDate are forma yyyy-MM-dd.");

        var used = published();
        var free = articles.Where(a => !used.Contains(a.Title) && !a.Aliases.Any(used.Contains)).ToList();
        var found = new List<Anniversary>();
        try
        {
            for (var i = 0; i < days; i++)
                found.AddRange(Match(await DayAsync(start.AddDays(i), cancellationToken), start.AddDays(i), free));
        }
        catch (SourceException e)
        {
            return ToolResult<Candidates>.Fail(e.Code, e.Message, e.Retryable);
        }
        // Subiectele principale au aliasuri; articolele-rival nu. Ordinea se rotește cu ziua.
        var topics = free.Where(a => a.Aliases.Count > 0 || a.Specs.Count > 0).Select(a => a.Title)
            .OrderBy(t => t, StringComparer.Ordinal).ToList();
        var shift = topics.Count == 0 ? 0 : start.DayNumber % topics.Count;
        return ToolResult<Candidates>.Ok(new Candidates(
            [.. found.DistinctBy(a => (a.Equipment, a.Year, a.Event))],
            [.. topics.Skip(shift).Concat(topics.Take(shift)).Take(MaxTopics)]));
    }

    private async Task<string> DayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var url = $"https://api.wikimedia.org/feed/v1/wikipedia/en/onthisday/events/{day.Month:00}/{day.Day:00}";
        if (store.ReadCache(url, CacheAge) is { } cached) return cached;
        var body = Encoding.UTF8.GetString(await http.GetAsync(url, MaxJsonBytes, cancellationToken));
        store.WriteCache(url, body);
        return body;
    }

    private static IEnumerable<Anniversary> Match(string body, DateOnly day, List<Article> free)
    {
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("events", out var events)) yield break;
        foreach (var item in events.EnumerateArray())
        {
            var text = item.GetProperty("text").GetString() ?? "";
            if (!MediaRules.EventAllowed(text)) continue;
            var pages = item.TryGetProperty("pages", out var list)
                ? list.EnumerateArray().Select(p => p.GetProperty("titles").GetProperty("normalized").GetString()).ToHashSet()
                : [];
            foreach (var article in free)
            {
                var by = pages.Contains(article.Title) ? "linked article"
                    : MediaRules.Relevant([article.Title, .. article.Aliases], text) ? "named in event" : null;
                if (by is not null)
                    yield return new Anniversary(article.Title, day.ToString("MM-dd", CultureInfo.InvariantCulture),
                        item.GetProperty("year").GetInt32(), text.Length <= 400 ? text : text[..400], by);
            }
        }
    }
}
