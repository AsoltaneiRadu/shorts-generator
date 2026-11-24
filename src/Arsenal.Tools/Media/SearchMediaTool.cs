using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools.Rendering;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools.Media;

public sealed record MediaHit(string MediaId, string Kind, string Title, string Author, string License);

/// <summary>Caută pe Wikimedia Commons, verifică licența, descarcă și înregistrează în catalog.</summary>
public sealed class SearchMediaTool(
    SafeHttp http, MediaStore store, FactSearch facts, IReadOnlyList<Article> articles, string folder) : IMediaCatalog
{
    public const int MinMedia = 3;
    private const int MaxImageBytes = 20_000_000;
    private const int MaxJsonBytes = 5_000_000;
    private static readonly TimeSpan CacheAge = TimeSpan.FromDays(7);

    public AIFunction Create() => AIFunctionFactory.Create(SearchAsync, "search_military_media");

    [Description("Finds photos of one equipment with a verified free license and returns mediaIds for render_short. "
        + "Earlier results for the same equipment are included.")]
    internal async Task<ToolResult<IReadOnlyList<MediaHit>>> SearchAsync(
        [Description("Equipment name from the corpus, for example 'M1 Abrams'.")] string equipment,
        [Description("Optional extra English words, for example 'museum' or 'training'.")] string? details = null,
        [Description("How many new photos to accept, from 1 to 10.")] int limit = 6,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 10) return Fail("invalid_limit", "limit trebuie să fie între 1 și 10.");
        if (details?.Length > 80) return Fail("invalid_details", "details are cel mult 80 de caractere.");
        if (string.IsNullOrWhiteSpace(equipment) || facts.Resolve(equipment) is not { } title)
            return Fail("unknown_equipment", "Echipamentul nu este în corpus sau numele e ambiguu.");

        var article = articles.First(a => a.Title == title);
        string[] names = [article.Title, .. article.Aliases];
        SourceException? problem = null;
        try
        {
            await CollectAsync(title, names, Words(details), limit, cancellationToken);
        }
        catch (SourceException e)
        {
            problem = e;
        }
        var known = store.ForEquipment(title).Where(m => File.Exists(m.FilePath)).ToList();
        if (known.Count >= MinMedia)
            return ToolResult<IReadOnlyList<MediaHit>>.Ok(
                [.. known.Select(m => new MediaHit(m.Id, m.Kind, m.Title, m.Author, m.License))]);
        if (problem is not null) return Fail(problem.Code, problem.Message, problem.Retryable);
        return Fail("insufficient_media", $"Doar {known.Count} materiale acceptate pentru {title}; sunt necesare {MinMedia}.");
    }

    public MediaFile? Find(string mediaId) =>
        store.Find(mediaId) is { } m && File.Exists(m.FilePath)
            ? new MediaFile(m.Id, m.FilePath, m.Kind == "video" ? MediaKind.Video : MediaKind.Image)
            : null;

    /// <summary>Atribuirile pentru descriere, doar din metadatele verificate.</summary>
    public static string Attribution(IEnumerable<MediaRecord> media) =>
        string.Join('\n', media.DistinctBy(m => m.Id).Select(m =>
            $"\"{m.Title}\" by {m.Author}, {m.License}{(m.LicenseUrl.Length > 0 ? $" ({m.LicenseUrl})" : "")}, {m.PageUrl} (cropped, color graded)"));

    private async Task CollectAsync(string title, string[] names, string details, int limit, CancellationToken cancellationToken)
    {
        var url = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&gsrnamespace=6"
            + "&gsrlimit=40&prop=imageinfo&iiprop=url%7Csize%7Cmime%7Cextmetadata&iiurlwidth=3840&gsrsearch="
            + Uri.EscapeDataString($"{MediaRules.SearchName(names)} {details} filetype:bitmap");
        var body = store.ReadCache(url, CacheAge);
        if (body is null)
        {
            body = Encoding.UTF8.GetString(await http.GetAsync(url, MaxJsonBytes, cancellationToken));
            store.WriteCache(url, body);
        }
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("query", out var query)) return;

        var accepted = 0;
        foreach (var page in query.GetProperty("pages").EnumerateArray()
            .OrderBy(p => p.TryGetProperty("index", out var i) ? i.GetInt32() : int.MaxValue))
        {
            if (accepted >= limit) return;
            if (Candidate(page, title, names) is not var (record, source)) continue;
            if (store.Find(record.Id) is { } old && File.Exists(old.FilePath)) continue;
            byte[] data;
            try
            {
                data = await http.GetAsync(source, MaxImageBytes, cancellationToken);
            }
            catch (SourceException)
            {
                continue; // un fișier indisponibil nu oprește căutarea
            }
            if (MediaRules.ImageExtension(data) is not { } extension) continue;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(Path.GetFullPath(folder), record.Id + extension);
            await File.WriteAllBytesAsync(path, data, cancellationToken);
            store.Save(record with { FilePath = path });
            accepted++;
        }
    }

    private static (MediaRecord Record, string Source)? Candidate(JsonElement page, string title, string[] names)
    {
        if (!page.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0) return null;
        var info = infos[0];
        if (!info.TryGetProperty("extmetadata", out var meta)) return null;
        string Meta(string name) => meta.TryGetProperty(name, out var m) && m.TryGetProperty("value", out var v)
            ? MediaRules.Clean(v.ToString()) : "";

        var (code, license, author) = (Meta("License"), Meta("LicenseShortName"), Meta("Artist"));
        var name = page.GetProperty("title").GetString()!.Replace("File:", "");
        var (description, categories) = (Meta("ImageDescription"), Meta("Categories"));
        if (!MediaRules.LicenseAllowed(code, license, Meta("Restrictions")) || !MediaRules.AuthorAllowed(code, author)) return null;
        if (Math.Min(info.GetProperty("width").GetInt32(), info.GetProperty("height").GetInt32()) < MediaRules.MinSide) return null;
        if (info.GetProperty("mime").GetString() is not "image/jpeg") return null;
        // Titlul sau descrierea numește subiectul; categoriile singure includ și fotografii de ansamblu.
        if (!MediaRules.Relevant(names, $"{name} {description}") || !MediaRules.ContentAllowed(name, description, categories)) return null;

        var source = (info.TryGetProperty("thumburl", out var thumb) ? thumb : info.GetProperty("url")).GetString()!;
        var record = new MediaRecord($"commons-{page.GetProperty("pageid").GetInt64()}", title, Short(name),
            author.Length > 0 ? Short(author) : "unknown author", license, Meta("LicenseUrl"),
            info.GetProperty("descriptionurl").GetString()!, "", "image");
        return (record, source);
    }

    // Doar cuvinte: modelul nu poate adăuga operatori de căutare.
    private static string Words(string? text) =>
        string.Join(' ', new string([.. (text ?? "").Select(c => char.IsLetterOrDigit(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string Short(string text) => text.Length <= 120 ? text : text[..120];

    private static ToolResult<IReadOnlyList<MediaHit>> Fail(string code, string message, bool retryable = false) =>
        ToolResult<IReadOnlyList<MediaHit>>.Fail(code, message, retryable);
}
