using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools.Media;
using Microsoft.Extensions.AI;

namespace Arsenal.Tools.Publishing;

public sealed record VideoMetadata(string Title, string Description, IReadOnlyList<string> Tags);

/// <summary>Încărcarea propriu-zisă. Implementarea reală e YouTube; testele folosesc una falsă.</summary>
public interface IVideoPublisher
{
    Task<IReadOnlyList<string>> MyChannelsAsync(CancellationToken cancellationToken);

    /// <summary>Încarcă privat. O excepție după ce încărcarea a început lasă starea necunoscută.</summary>
    Task<string> UploadPrivateAsync(string path, VideoMetadata metadata, CancellationToken cancellationToken);
}

public sealed class PublishException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record UploadedVideo(string VideoId, string Url, string Privacy);

/// <summary>Ce vede omul înainte să decidă și amprenta exactă a ceea ce aprobă.</summary>
public sealed record ApprovalView(string Text, string ArgsHash, string Sha256);

/// <summary>Construiește descrierea finală și amprenta aprobării; partea ce nu vine de la model e scrisă de cod.</summary>
public sealed class UploadPlan(string workFolder, IReadOnlyDictionary<string, Chunk> chunks, MediaStore media, bool requireVideo = true)
{
    public const string Disclosure = "Script written with AI assistance from cited sources. Narration-free text on screen.";

    public (RenderRecord Record, VideoMetadata Metadata)? Build(UploadRequest request, out string? problem)
    {
        problem = null;
        if (RenderRecord.Load(workFolder, request.RenderId ?? "") is not { } record || (requireVideo && !File.Exists(record.VideoPath)))
        {
            problem = "Nu există o randare finalizată cu acest renderId.";
            return null;
        }
        if (request.Title is not { Length: > 0 and <= 100 } || request.Title.Contains('<') || request.Title.Contains('>'))
            problem = "title are între 1 și 100 de caractere, fără < și >.";
        else if (request.Description is not { Length: > 0 and <= 1500 } || request.Description.Contains('<') || request.Description.Contains('>'))
            problem = "description are între 1 și 1500 de caractere, fără < și >.";
        else if (request.Tags is null || request.Tags.Count > 12 || request.Tags.Any(t => t is not { Length: > 0 and <= 30 } || t.Contains(',')))
            problem = "Cel mult 12 tags, fiecare de 1-30 de caractere, fără virgulă.";
        if (problem is not null) return null;

        var sources = record.ChunkIds.Where(chunks.ContainsKey).Select(id => chunks[id])
            .DistinctBy(c => c.Url).Select(c => $"{c.Equipment}: {c.Url} (revision {c.RevisionId}, CC BY-SA 4.0)");
        var images = SearchMediaTool.Attribution(record.MediaIds.Select(media.Find).OfType<MediaRecord>());
        var description = new StringBuilder(request.Description!.Trim()).Append("\n\nFacts: Wikipedia, ")
            .AppendJoin("; ", sources).Append("\nImages:\n").Append(images).Append('\n').Append(Disclosure).ToString();
        // YouTube acceptă cel mult 5.000 de caractere; atribuirile nu se taie, deci respingem.
        if (description.Length > 5000)
        {
            problem = "Descrierea cu atribuirile depășește 5.000 de caractere; scurtează textul.";
            return null;
        }
        return (record, new VideoMetadata(request.Title!.Trim(), description, [.. request.Tags!.Select(t => t.Trim())]));
    }

    public static string Hash(RenderRecord record, VideoMetadata metadata, string? scheduledAt)
    {
        var canonical = JsonSerializer.Serialize(new { record.RenderId, record.Sha256, metadata.Title, metadata.Description, metadata.Tags, scheduledAt });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public ApprovalView View(RenderRecord record, VideoMetadata metadata, string? scheduledAt)
    {
        var text = new StringBuilder()
            .AppendLine("=== APROBARE UPLOAD (privat) ===")
            .AppendLine($"Titlu: {metadata.Title}")
            .AppendLine($"Tags: {string.Join(", ", metadata.Tags)}")
            .AppendLine($"Oră propusă (doar în calendar): {scheduledAt ?? "-"}")
            .AppendLine($"Fișier: {record.VideoPath}")
            .AppendLine($"Durată: {record.Seconds:F1} s · SHA-256: {record.Sha256}")
            .AppendLine($"Echipament: {record.Equipment}")
            .AppendLine($"Pași parcurși: {string.Join(" → ", record.Steps)}")
            .AppendLine("--- Descriere completă ---")
            .AppendLine(metadata.Description)
            .ToString();
        return new ApprovalView(text, Hash(record, metadata, scheduledAt), record.Sha256);
    }
}

public sealed record UploadRequest(
    [property: Description("renderId returned by render_short.")] string RenderId,
    [property: Description("YouTube title, max 100 characters, curious but true, ends with #Shorts.")] string Title,
    [property: Description("2-3 sentences. Sources, image credits and the AI disclosure are added by the system.")] string Description,
    [property: Description("Up to 12 short tags.")] IReadOnlyList<string> Tags,
    [property: Description("Optional planned time, ISO 8601 with offset; kept for the calendar, not sent to YouTube.")] string? ScheduledAt);

/// <summary>
/// Încarcă doar ce a aprobat omul, doar privat și o singură dată per video. Aprobarea vine prin mecanismul MAF;
/// aici verificăm din nou, în cod, că există o aprobare pentru exact aceleași argumente.
/// </summary>
public sealed class UploadTool(
    UploadPlan plan, MemoryStore memory, IVideoPublisher publisher, string channelId, TaskContext context, Action<string>? log = null)
{
    public const string Name = "upload_youtube";

    public AIFunction Create() => AIFunctionFactory.Create(UploadAsync, Name);

    [Description("Uploads a rendered video to YouTube as PRIVATE. Requires human approval; a rejection comes back with "
        + "the reason: change what was criticized and propose again, never resend the same arguments.")]
    internal async Task<ToolResult<UploadedVideo>> UploadAsync(UploadRequest request, CancellationToken cancellationToken)
    {
        if (plan.Build(request, out var problem) is not var (record, metadata)) return Fail("invalid_upload", problem!);
        var hash = UploadPlan.Hash(record, metadata, request.ScheduledAt);
        if (memory.LatestApproval(record.Sha256) is not { Approved: true } approval || approval.ArgsHash != hash)
            return Fail("not_approved", "Nu există o aprobare umană pentru exact aceste argumente.");

        try
        {
            if (string.IsNullOrWhiteSpace(channelId)) return Fail("channel_not_configured", "Youtube:ChannelId lipsește din configurare.");
            var mine = await publisher.MyChannelsAsync(cancellationToken);
            if (!mine.Contains(channelId)) return Fail("wrong_channel", "Contul autentificat nu deține canalul configurat.");
        }
        catch (PublishException e)
        {
            return Fail(e.Code, e.Message);
        }

        if (!memory.ReserveUpload(record.Sha256))
            return Fail("upload_state_unknown", "Video-ul a mai fost încercat; verifică manual în YouTube Studio înainte de orice reîncercare.");
        string videoId;
        try
        {
            videoId = await publisher.UploadPrivateAsync(record.VideoPath, metadata, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Încărcarea poate să fi reușit pe server: nu reîncercăm automat, decide omul.
            // Eroarea completă rămâne în log-ul local; modelul primește doar tipul ei.
            memory.MarkUploadUnknown(record.Sha256);
            log?.Invoke($"{DateTimeOffset.UtcNow:O} upload {record.Sha256[..Math.Min(12, record.Sha256.Length)]} întrerupt: {e}");
            return Fail("upload_state_unknown", $"Încărcarea s-a întrerupt ({e.GetType().Name}); verifică în YouTube Studio, "
                + "șterge clipul dacă e blocat, apoi rulează upload-reset."); 
        }
        try
        {
            memory.CompleteUpload(record.Sha256, videoId, record.Equipment);
        }
        catch (Exception e) when (e is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Video-ul e urcat; rezervarea rămâne și împiedică un al doilea upload.
            return Fail("local_write_failed", $"Video-ul {videoId} e urcat privat, dar istoricul nu s-a salvat. Nu reîncerca.");
        }
        context.VideoId = videoId;
        // În dry-run nimic nu ajunge pe YouTube; rezultatul trebuie să spună asta modelului și omului.
        if (publisher is DryRunPublisher)
            return ToolResult<UploadedVideo>.Ok(new UploadedVideo(videoId, "none: dry-run, nothing was uploaded", "simulated"));
        return ToolResult<UploadedVideo>.Ok(new UploadedVideo(videoId, $"https://youtube.com/shorts/{videoId}", "private"));
    }

    private static ToolResult<UploadedVideo> Fail(string code, string message) => ToolResult<UploadedVideo>.Fail(code, message);
}

public enum GateDecision { Approved, Rejected, AutoRejected, Invalid }

public sealed record GateResult(GateDecision Decision, string Reason);

/// <summary>Arată omului ce aprobă, notează decizia și refuză din cod argumentele deja respinse.</summary>
/// <summary>Pentru --dry-run: nu contactează YouTube.</summary>
public sealed class DryRunPublisher(string channelId) : IVideoPublisher
{
    public Task<IReadOnlyList<string>> MyChannelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([channelId]);

    public Task<string> UploadPrivateAsync(string path, VideoMetadata metadata, CancellationToken cancellationToken) =>
        Task.FromResult("dry-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..11]);
}

public sealed class ApprovalGate(UploadPlan plan, MemoryStore memory, Func<string, (bool Approved, string Reason)> human)
{
    public static UploadRequest? Read(FunctionCallContent call)
    {
        if (call.Name != UploadTool.Name || call.Arguments?.TryGetValue("request", out var value) != true || value is null) return null;
        try
        {
            var json = value is JsonElement element ? element.GetRawText() : JsonSerializer.Serialize(value);
            return JsonSerializer.Deserialize<UploadRequest>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public GateResult Decide(UploadRequest? request)
    {
        if (request is null || plan.Build(request, out var problem) is not var (record, metadata))
            return new(GateDecision.Invalid, "Cererea de upload nu e validă; corecteaz-o înainte de aprobare.");
        var view = plan.View(record, metadata, request.ScheduledAt);
        if (memory.RejectionFor(view.ArgsHash) is { } earlier)
            return new(GateDecision.AutoRejected, $"Exact aceste argumente au fost deja respinse: {earlier}. Schimbă ce s-a criticat.");

        var watch = Stopwatch.StartNew();
        var (approved, reason) = human(view.Text);
        reason = (reason ?? "").Trim();
        if (!approved && reason.Length == 0) reason = "respins fără motiv";
        memory.RecordApproval(view.Sha256, view.ArgsHash, approved, reason, watch.Elapsed);
        return new(approved ? GateDecision.Approved : GateDecision.Rejected, reason);
    }
}
