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

[Description("Type is one of: dossier (kicker, name, 1-3 facts), stats (title, 2-4 rows), compare (title, unit, 2-4 items), "
    + "timeline (title, 2-4 events), scale (name, lengthM). Fill only the fields of that type.")]
public sealed record GraphicSpec(
    string Type, string? Kicker = null, string? Name = null, IReadOnlyList<string>? Facts = null, string? Title = null,
    string? Unit = null, IReadOnlyList<GraphicRow>? Rows = null, IReadOnlyList<GraphicItem>? Items = null,
    IReadOnlyList<GraphicEvent>? Events = null, double? LengthM = null);

public sealed record ScenarioScene(
    [property: Description("Text typed on screen, 6-16 words.")] string Text,
    [property: Description("mediaId from search_military_media. With a graphic it must be an image, used as background.")] string? MediaId,
    [property: Description("Optional graphic instead of photo or video. Not allowed in the first scene.")] GraphicSpec? Graphic,
    [property: Description("chunkIds from search_military_facts that support every fact in this scene.")] IReadOnlyList<string> ChunkIds);

public sealed record Scenario(
    [property: Description("Small hook line, max 30 characters.")] string HookSmall,
    [property: Description("Big hook line, max 22 characters.")] string HookBig,
    IReadOnlyList<ScenarioScene> Scenes);

public sealed record RenderedShort(string RenderId, double Seconds, string Sha256);

/// <summary>Construiește un folder izolat pentru job și pornește rendererul.</summary>
public sealed class RenderShortTool(
    IRenderer renderer, IMediaCatalog media, string workFolder, Func<double> limit, string credit)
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
        // Verificarea valorilor în fragmente (FactGuard) vine în faza 6; aici cerem măcar o sursă.
        var unsourced = scenario.Scenes.Select((s, i) => (Scene: s, Number: i + 1))
            .FirstOrDefault(x => x.Scene.ChunkIds is not { Count: > 0 } && HasFigures(x.Scene));
        if (unsourced.Scene is not null)
            return Fail("missing_source", $"Scena {unsourced.Number} are cifre, dar niciun chunkId.");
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
        return all.Where(p => p.Value is not null).ToDictionary();
    }

    private static bool HasFigures(ScenarioScene scene) =>
        scene.Text.Any(char.IsDigit) || scene.Graphic is not null;

    private static ToolResult<RenderedShort> Fail(string code, string message) => ToolResult<RenderedShort>.Fail(code, message);
}
