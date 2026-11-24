namespace Arsenal.Agent;

/// <summary>Prețuri API în USD pe milionul de tokens, verificate la 2026-11-24.</summary>
public static class ModelPricing
{
    private sealed record Price(decimal Input, decimal Output, decimal LongInput, decimal LongOutput);

    private const long LongPromptTokens = 100_000;

    private static readonly Dictionary<string, Price> Prices = new()
    {
        ["claude-haiku-5-5"] = new(0.10m, 0.50m, 0.50m, 2.50m),
        ["claude-sonnet-5-5"] = new(2m, 10m, 2m, 10m)
    };

    public static bool IsKnown(string model) => Prices.ContainsKey(model);

    public static decimal Cost(string model, long inputTokens, long outputTokens)
    {
        var price = Prices[model];
        var isLong = inputTokens > LongPromptTokens;
        return (inputTokens * (isLong ? price.LongInput : price.Input)
            + outputTokens * (isLong ? price.LongOutput : price.Output)) / 1_000_000m;
    }
}
