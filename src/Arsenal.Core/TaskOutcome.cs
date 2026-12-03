namespace Arsenal.Core;

public enum TaskOutcomeKind { Completed, Partial, Escalated, Failed }

public enum EscalationReason
{
    InsufficientMedia,
    UnsupportedFact,
    AmbiguousFact,
    BudgetReached,
    ContentFiltered,
    PermanentApiError,
    UploadStateUnknown,
    ApprovalRejected
}

/// <summary>Ce primește omul ca să poată decide.</summary>
public sealed record Escalation(
    EscalationReason Reason,
    string Subject,
    string Missing,
    IReadOnlyList<string> Attempted,
    IReadOnlyList<string> Options);

/// <summary>Cum s-a încheiat o sarcină.</summary>
public sealed record TaskOutcome
{
    private TaskOutcome() { }

    public TaskOutcomeKind Kind { get; private init; }
    public string Summary { get; private init; } = "";
    public Escalation? Escalation { get; private init; }

    public static TaskOutcome Completed(string summary) =>
        new() { Kind = TaskOutcomeKind.Completed, Summary = summary };

    public static TaskOutcome Failed(string summary) =>
        new() { Kind = TaskOutcomeKind.Failed, Summary = summary };

    /// <summary>Rezultat incomplet, de exemplu la atingerea bugetului; merge mereu la om.</summary>
    public static TaskOutcome Partial(string summary, Escalation escalation)
    {
        ArgumentNullException.ThrowIfNull(escalation);
        return new() { Kind = TaskOutcomeKind.Partial, Summary = summary, Escalation = escalation };
    }

    public static TaskOutcome Escalated(Escalation escalation)
    {
        ArgumentNullException.ThrowIfNull(escalation);
        return new() { Kind = TaskOutcomeKind.Escalated, Summary = escalation.Missing, Escalation = escalation };
    }
}
