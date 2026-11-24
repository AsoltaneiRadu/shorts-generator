using System.Text.Json;
using Arsenal.Core;

namespace Arsenal.Tests;

public class CoreTests
{
    private static readonly Escalation Sample = new(
        EscalationReason.BudgetReached, "M1 Abrams", "greutatea variantei", ["2 căutări"], ["alt subiect"]);

    [Fact]
    public void DefaultBudget_MatchesProposal()
    {
        Assert.Equal(12, AgentBudget.Default.MaxIterations);
        Assert.Equal(20, AgentBudget.Default.MaxToolCalls);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(12, 0)]
    [InlineData(-1, 20)]
    public void Budget_RejectsNonPositiveLimits(int iterations, int toolCalls) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentBudget(iterations, toolCalls));

    [Fact]
    public void ToolResult_Ok_HasDataAndNoError()
    {
        var result = ToolResult<int>.Ok(3);
        Assert.Equal(ToolStatus.Ok, result.Status);
        Assert.Equal(3, result.Data);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public void ToolResult_Fail_SerializesReadableStatusForModel()
    {
        var json = JsonSerializer.Serialize(ToolResult<string>.Fail("timeout", "Sursa nu răspunde.", retryable: true));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Error", doc.RootElement.GetProperty("Status").GetString());
        Assert.Equal("timeout", doc.RootElement.GetProperty("ErrorCode").GetString());
        Assert.True(doc.RootElement.GetProperty("Retryable").GetBoolean());
    }

    [Fact]
    public void ToolResult_Fail_RequiresErrorCode() =>
        Assert.Throws<ArgumentException>(() => ToolResult<string>.Fail(" ", "mesaj"));

    [Fact]
    public void Partial_KeepsEscalationContext()
    {
        var outcome = TaskOutcome.Partial("scenariu neverificat", Sample);
        Assert.Equal(TaskOutcomeKind.Partial, outcome.Kind);
        Assert.Equal(EscalationReason.BudgetReached, outcome.Escalation?.Reason);
    }

    [Fact]
    public void Escalated_RequiresContext() =>
        Assert.Throws<ArgumentNullException>(() => TaskOutcome.Escalated(null!));
}
