namespace Arsenal.Core;

/// <summary>Limitele unei sarcini. Valorile implicite sunt cele declarate în propunere.</summary>
public sealed record AgentBudget
{
    public static AgentBudget Default { get; } = new(12, 20);

    public AgentBudget(int maxIterations, int maxToolCalls)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxIterations);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxToolCalls);
        MaxIterations = maxIterations;
        MaxToolCalls = maxToolCalls;
    }

    public int MaxIterations { get; }
    public int MaxToolCalls { get; }
}
