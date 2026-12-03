using Arsenal.Core;

namespace Arsenal.Tools;

public sealed record ToolStep(string Tool, string? ErrorCode, string? Message);

/// <summary>Ce s-a întâmplat în sarcina curentă. Îl completează codul, nu modelul.</summary>
public sealed class TaskContext(int maxToolCalls)
{
    private readonly List<ToolStep> _steps = [];
    private readonly HashSet<string> _chunks = [];

    public IReadOnlyList<ToolStep> Steps => _steps;
    public IReadOnlySet<string> RetrievedChunks => _chunks;
    public int FactFailures { get; private set; }
    public bool ToolLimitReached { get; private set; }
    public bool IterationLimitReached { get; set; }
    public string? RenderId { get; set; }
    public string? VideoId { get; set; }

    /// <summary>Echipament cerut, dar absent din corpus; o căutare generală reușită nu rezolvă problema.</summary>
    public string? MissingEquipment { get; set; }

    /// <summary>Pornește altă sarcină; fragmentele citite rămân valabile în sesiune.</summary>
    public void Start()
    {
        _steps.Clear();
        (FactFailures, ToolLimitReached, IterationLimitReached, RenderId, VideoId, MissingEquipment) = (0, false, false, null, null, null);
    }

    public bool TryUseTool()
    {
        if (_steps.Count >= maxToolCalls) ToolLimitReached = true;
        return !ToolLimitReached;
    }

    public void Add(ToolStep step) => _steps.Add(step);
    public void Retrieved(IEnumerable<string> chunkIds) => _chunks.UnionWith(chunkIds);
    public int CountFactFailure() => ++FactFailures;

    /// <summary>Ultima problemă care nu a fost rezolvată de un apel reușit al aceluiași tool.</summary>
    public (EscalationReason Reason, ToolStep Step)? Blocking()
    {
        if (MissingEquipment is { } missing)
            return (EscalationReason.UnsupportedFact, new ToolStep("search_military_facts", "unknown_equipment", $"Nu există surse în corpus pentru {missing}."));
        foreach (var step in Enumerable.Reverse(_steps.GroupBy(s => s.Tool).Select(g => g.Last()).OrderBy(s => _steps.IndexOf(s)).ToList()))
        {
            EscalationReason? reason = step.ErrorCode switch
            {
                "insufficient_media" => EscalationReason.InsufficientMedia,
                "unsupported_fact" => EscalationReason.UnsupportedFact,
                "ambiguous_fact" => EscalationReason.AmbiguousFact,
                "no_results" when step.Tool == "search_military_facts" => EscalationReason.UnsupportedFact,
                "timeout" or "source_error" or "source_busy" or "forbidden_host" or "render_failed" or "renderer_missing" or "invalid_video"
                    or "tool_error" or "wrong_channel" or "channel_not_configured" or "youtube_not_configured" => EscalationReason.PermanentApiError,
                "upload_state_unknown" or "local_write_failed" => EscalationReason.UploadStateUnknown,
                _ => null
            };
            if (reason is { } r) return (r, step);
        }
        return null;
    }
}
