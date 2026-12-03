using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arsenal.Core;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools.Rendering;

public enum MediaKind { Image, Video }

/// <summary>Un fișier deja descărcat și cu licența verificată.</summary>
public sealed record MediaFile(string Id, string Path, MediaKind Kind);

public interface IMediaCatalog
{
    MediaFile? Find(string mediaId);
}

public sealed record GraphicRow(string Label, string Value, string Unit);
public sealed record GraphicItem(string Name, string Value);
public sealed record GraphicEvent(string Year, string Text);

public sealed record GraphicSpec(
    [property: Description("Exactly one of: dossier (kicker, name, facts: 1-3 texts of max 24 characters), stats (title, rows: 2-4, "
        + "every value a figure), compare (title, unit, items: 2-4, every value a figure), timeline (title, events: 2-4), "
        + "scale (name, lengthM). Fill only the fields of that type; other texts have max 48 characters.")]
    string Type, string? Kicker = null, string? Name = null, IReadOnlyList<string>? Facts = null, string? Title = null,
    string? Unit = null, IReadOnlyList<GraphicRow>? Rows = null, IReadOnlyList<GraphicItem>? Items = null,
    IReadOnlyList<GraphicEvent>? Events = null, double? LengthM = null);

public sealed record FactClaim(
    [property: Description("The figure as shown, for example 63 or 4,520.")] string Value,
    [property: Description("Unit as in the fragment, for example ST, t, lb, mph; empty for years and counts.")] string Unit,
    [property: Description("Variant the figure belongs to, for example M1A1; null if none.")] string? Variant,
    string ChunkId);

public static class RenderLimits
{
    public const int MaxFactFailures = 3;
}

public sealed record ScenarioScene(
    [property: Description("Text typed on screen, 6-16 words.")] string Text,
    [property: Description("mediaId from search_military_media. With a graphic it must be an image, used as background.")] string? MediaId,
    [property: Description("Optional graphic instead of photo or video. Not allowed in the first scene.")] GraphicSpec? Graphic,
    [property: Description("chunkIds from search_military_facts that support every fact in this scene.")] IReadOnlyList<string> ChunkIds,
    [property: Description("One claim for every figure shown in this scene (text, graphic; hook in scene 1).")] IReadOnlyList<FactClaim> Claims);

public sealed record Scenario(
    [property: Description("Small hook line. HARD LIMIT 30 characters, count them; 2 to 4 words.")] string HookSmall,
    [property: Description("Big hook line. HARD LIMIT 22 characters, count them; 1 to 3 words.")] string HookBig,
    IReadOnlyList<ScenarioScene> Scenes);

public sealed record RenderedShort(string RenderId, double Seconds, string Sha256);

/// <summary>Construiește un folder izolat pentru job și pornește rendererul.</summary>
public sealed class RenderShortTool(
    IRenderer renderer, IMediaCatalog media, string workFolder, Func<double> limit, string credit,
    FactGuard guard, TaskContext context)
{
    private const double WordsPerSecond = 2.2;
    private const double TailSeconds = 0.9;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static double EstimateSeconds(Scenario scenario) =>
        scenario.Scenes.Sum(s => s.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length) / WordsPerSecond + TailSeconds;

    public AIFunction Create() => AIFunctionFactory.Create(RenderAsync, "render_short");

    [Description("Renders the vertical video (several minutes). Returns a renderId. Does not publish anything.")]
    internal async Task<ToolResult<RenderedShort>> RenderAsync(Scenario scenario, CancellationToken cancellationToken)
    {
        var maxSeconds = limit();
        if (scenario?.Scenes is not { Count: >= 3 and <= 8 } || scenario.Scenes.Any(s => s is null))
            return Fail("invalid_scenes", "Scenariul are între 3 și 8 scene.");
        if (scenario.Scenes.Any(s => string.IsNullOrWhiteSpace(s.Text)))
            return Fail("invalid_scenes", "Fiecare scenă are text.");
        if (scenario.HookSmall is not { Length: > 0 and <= 30 } || scenario.HookBig is not { Length: > 0 and <= 22 })
            return Fail("invalid_hook", $"HookSmall are cel mult 30 de caractere (acum {scenario.HookSmall?.Length ?? 0}), HookBig cel mult 22 (acum {scenario.HookBig?.Length ?? 0}).");
        if (!scenario.Scenes.Any(s => s.ChunkIds is { Count: > 0 }))
            return Fail("missing_source", "Scenariul nu citează niciun fragment.");
        var problems = guard.Check(scenario, context.RetrievedChunks);
        if (problems.Count > 0)
        {
            context.CountFactFailure();
            var code = problems.All(p => p.Contains("variant")) ? "ambiguous_fact" : "unsupported_fact";
            return Fail(code, string.Join("; ", problems.Take(8)));
        }
        var estimate = EstimateSeconds(scenario);
        if (estimate > maxSeconds)
            return Fail("too_long", $"Durata estimată e {estimate:F1} s, peste limita de {maxSeconds:F0} s. Scurtează textul.");

        var id = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(Path.GetFullPath(workFolder), id);
        Directory.CreateDirectory(folder);
        try
        {
            var scenes = new List<Dictionary<string, object?>>();
            foreach (var scene in scenario.Scenes)
            {
                MediaFile? file = null;
                if (scene.MediaId is not null && (file = media.Find(scene.MediaId)) is null)
                    return Fail("unknown_media", $"mediaId necunoscut: {scene.MediaId}");
                if (scene.Graphic is null && file is null)
                    return Fail("missing_visual", "Fiecare scenă are mediaId sau grafic.");
                if (scene.Graphic is not null && file?.Kind == MediaKind.Video)
                    return Fail("invalid_media", "Fundalul unui grafic trebuie să fie imagine.");

                string? name = null;
                if (file is not null)
                {
                    name = $"media{scenes.Count}{Path.GetExtension(file.Path).ToLowerInvariant()}";
                    File.Copy(file.Path, Path.Combine(folder, name));
                }
                var item = new Dictionary<string, object?> { ["text"] = scene.Text };
                if (scene.Graphic is not null) item["graphic"] = Graphic(scene.Graphic, name);
                else item[file!.Kind == MediaKind.Video ? "video" : "image"] = name;
                scenes.Add(item);
            }
            var job = new Dictionary<string, object?>
            {
                ["schemaVersion"] = 1,
                ["template"] = "arms-v1",
                ["hook"] = new[] { scenario.HookSmall, scenario.HookBig },
                ["scenes"] = scenes,
                ["credit"] = credit,
                ["seed"] = Convert.ToInt32(id[..7], 16),
                ["maxSeconds"] = maxSeconds
            };
            await File.WriteAllTextAsync(Path.Combine(folder, "job.json"), JsonSerializer.Serialize(job, Json), cancellationToken);
            var video = await renderer.RenderAsync(folder, maxSeconds, cancellationToken);
            var cited = scenario.Scenes.SelectMany(s => (s.ChunkIds ?? []).Concat((s.Claims ?? []).Select(c => c.ChunkId))).Distinct();
            new Publishing.RenderRecord(id, guard.Equipment(scenario) ?? "unknown", video.Path, video.Seconds, video.Sha256,
                [.. scenario.Scenes.Select(s => s.MediaId).OfType<string>().Distinct()], [.. cited],
                [.. context.Steps.Select(s => s.Tool)]).Save(folder);
            context.RenderId = id;
            return ToolResult<RenderedShort>.Ok(new RenderedShort(id, Math.Round(video.Seconds, 1), video.Sha256));
        }
        catch (RenderException e)
        {
            return Fail(e.Code, e.Message);
        }
    }

    private static Dictionary<string, object?> Graphic(GraphicSpec spec, string? image)
    {
        var all = new Dictionary<string, object?>
        {
            ["type"] = spec.Type,
            ["kicker"] = spec.Kicker,
            ["name"] = spec.Name,
            ["facts"] = spec.Facts,
            ["title"] = spec.Title,
            ["unit"] = spec.Unit,
            ["rows"] = spec.Rows,
            ["items"] = spec.Items,
            ["events"] = spec.Events,
            ["length_m"] = spec.LengthM,
            ["image"] = image
        };
        // Câmpurile altor tipuri sunt ignorate; un tip necunoscut îl respinge rendererul.
        string[] allowed = spec.Type switch
        {
            "dossier" => ["kicker", "name", "facts"],
            "stats" => ["title", "rows"],
            "compare" => ["title", "unit", "items"],
            "timeline" => ["title", "events"],
            "scale" => ["name", "length_m"],
            _ => []
        };
        if (spec.Type == "compare") all["unit"] ??= "";
        return all.Where(p => p.Value is not null && (p.Key is "type" or "image" || allowed.Contains(p.Key))).ToDictionary();
    }

    private static ToolResult<RenderedShort> Fail(string code, string message) => ToolResult<RenderedShort>.Fail(code, message);
}
