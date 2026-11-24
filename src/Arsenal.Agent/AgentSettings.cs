using Arsenal.Core;

namespace Arsenal.Agent;

public sealed record AgentSettings
{
    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "claude-haiku-5-5";
    public int MaxOutputTokens { get; init; } = 6000;
    public int TimeoutSeconds { get; init; } = 120;
    public int MaxIterations { get; init; } = AgentBudget.Default.MaxIterations;
    public int MaxToolCalls { get; init; } = AgentBudget.Default.MaxToolCalls;
    public double TaskTimeoutMinutes { get; init; } = 20;
    public string CostStage { get; init; } = "dezvoltare";
    public decimal StageCapUsd { get; init; } = 0.70m;
    public decimal TotalCapUsd { get; init; } = 3.00m;

    /// <summary>Problemele de configurare; lista goală înseamnă că putem porni.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ApiKey)) errors.Add("Lipsește cheia Anthropic:ApiKey (dotnet user-secrets).");
        if (!ModelPricing.IsKnown(Model)) errors.Add($"Model fără preț cunoscut: {Model}.");
        if (string.IsNullOrWhiteSpace(CostStage)) errors.Add("Cost:Stage nu poate fi gol.");
        if (MaxOutputTokens <= 0 || TimeoutSeconds <= 0 || MaxIterations <= 0 || MaxToolCalls <= 0 || TaskTimeoutMinutes <= 0)
            errors.Add("Limitele trebuie să fie pozitive.");
        if (StageCapUsd <= 0 || TotalCapUsd <= 0) errors.Add("Plafoanele de cost trebuie să fie pozitive.");
        return errors;
    }

    // Un record afișează implicit toate câmpurile; cheia nu trebuie să ajungă în log.
    public override string ToString() => $"AgentSettings {{ Model = {Model}, Stage = {CostStage} }}";
}
