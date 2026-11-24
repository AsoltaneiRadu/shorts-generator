using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arsenal.Rag;

/// <summary>
/// Salvează articolele ca fișiere JSON, câte unul pe articol. Un articol deja salvat nu se mai descarcă,
/// deci ingestia se poate relua, iar corpusul rămâne la aceeași revizie.
/// </summary>
public sealed partial class WikipediaIngestor(HttpClient http, string folder, TimeSpan? pause = null)
{
    private const string License = "CC BY-SA 4.0";
    private const int MaxAttempts = 4;
    private readonly TimeSpan _pause = pause ?? TimeSpan.FromMilliseconds(500);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "ArsenalFiles/0.1 (university project; https://github.com/AsoltaneiRadu/shorts-generator)");
        return http;
    }

    public static IReadOnlyList<CorpusSource> LoadSources(string path) =>
        JsonSerializer.Deserialize<List<CorpusSource>>(File.ReadAllText(path), JsonSerializerOptions.Web) ?? [];

    public static IReadOnlyList<Article> LoadArticles(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal)
            .Select(f => JsonSerializer.Deserialize<Article>(File.ReadAllText(f))
                ?? throw new InvalidDataException($"Articol invalid: {Path.GetFileName(f)}"))];

    /// <summary>Întoarce câte articole au fost descărcate acum.</summary>
    public async Task<int> RunAsync(
        IEnumerable<CorpusSource> sources, Action<string> log, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        var downloaded = 0;
        foreach (var source in sources)
        {
            var path = Path.Combine(folder, FileName(source.Title));
            if (File.Exists(path)) continue;
            var article = await FetchAsync(source, cancellationToken);
            // Scriere în doi pași: o întrerupere nu lasă un articol pe jumătate.
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(article, Json) + "\n", cancellationToken);
            File.Move(path + ".tmp", path);
            downloaded++;
            log($"{article.Title}: revizia {article.RevisionId}, {article.Text.Length} caractere, {article.Specs.Count} specificații");
            await Task.Delay(_pause, cancellationToken);
        }
        return downloaded;
    }

    private async Task<Article> FetchAsync(CorpusSource source, CancellationToken cancellationToken)
    {
        var url = "https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&redirects=1"
            + "&prop=extracts%7Crevisions%7Cinfo&explaintext=1&exsectionformat=wiki&inprop=url"
            + "&rvprop=ids%7Ctimestamp%7Ccontent&rvslots=main&titles=" + Uri.EscapeDataString(source.Title);
        using var document = JsonDocument.Parse(await GetAsync(url, cancellationToken));
        var page = document.RootElement.GetProperty("query").GetProperty("pages")[0];
        if (page.TryGetProperty("missing", out _))
            throw new InvalidDataException($"Articolul nu există: {source.Title}");
        var revision = page.GetProperty("revisions")[0];
        return new Article(
            page.GetProperty("title").GetString()!,
            page.GetProperty("fullurl").GetString()!,
            revision.GetProperty("revid").GetInt64(),
            revision.GetProperty("timestamp").GetDateTimeOffset(),
            License,
            source.Aliases,
            InfoboxParser.Parse(revision.GetProperty("slots").GetProperty("main").GetProperty("content").GetString()!),
            page.GetProperty("extract").GetString()!);
    }

    private async Task<string> GetAsync(string url, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var response = await http.GetAsync(url, cancellationToken);
            var transient = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (!transient || attempt == MaxAttempts)
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(cancellationToken);
            }
            var wait = response.Headers.RetryAfter?.Delta ?? _pause * (2 * attempt);
            await Task.Delay(wait < TimeSpan.FromMinutes(1) ? wait : TimeSpan.FromMinutes(1), cancellationToken);
        }
    }

    private static string FileName(string title) => NotSafe().Replace(title.ToLowerInvariant(), "-").Trim('-') + ".json";

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotSafe();
}
