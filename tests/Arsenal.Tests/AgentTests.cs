using System.Runtime.CompilerServices;
using Anthropic.Exceptions;
using Arsenal.Agent;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Tools;
using Microsoft.Extensions.AI;

namespace Arsenal.Tests;

public sealed class AgentTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"arsenal-{Guid.NewGuid():N}.jsonl");
    private readonly List<string> _log = [];
    private static readonly AgentSettings Settings = new() { ApiKey = "test", TimeoutSeconds = 1 };

    private readonly string _db = Path.Combine(Path.GetTempPath(), $"arsenal-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_db);
    }

    private CostLedger Ledger(decimal cap = 0.10m) => new(_path, "test", cap, 1m);

    private async Task<TaskOutcome> Run(FakeModel model, CostLedger ledger)
    {
        var store = new MemoryStore(_db);
        store.RecordApproval("h", "a", true, "", TimeSpan.Zero);
        store.ReserveUpload("h");
        store.CompleteUpload("h", "v", "M1 Abrams");
        var agent = new ExplainerAgent(model, Settings, ledger, _log.Add, new UserTurn(), () => "none",
            new PublishHistoryTool(store).Create());
        return await agent.RunAsync("Propune un subiect", await agent.NewSessionAsync(), _ => { });
    }

    [Fact]
    public async Task Agent_CallsToolAndUsesResult()
    {
        var model = new FakeModel(
            [Call("get_publish_history", new() { ["limit"] = 5 }), Usage(100, 20)],
            [new TextContent("Propun Maus."), Usage(150, 10)]);
        var ledger = Ledger();

        var outcome = await Run(model, ledger);

        Assert.Equal(TaskOutcomeKind.Completed, outcome.Kind);
        Assert.Equal("Propun Maus.", outcome.Summary);
        Assert.Equal(2, model.Calls);
        Assert.Contains(model.LastMessages.SelectMany(m => m.Contents), c => c is FunctionResultContent);
        Assert.Contains(_log, l => l.Contains("M1 Abrams"));
        Assert.Equal(ModelPricing.Cost(Settings.Model, 250, 30), ledger.StageSpent);
    }

    [Fact]
    public async Task CostCap_BlocksBeforeCallingModel()
    {
        var model = new FakeModel([new TextContent("nu trebuie să ajungă aici")]);
        var outcome = await Run(model, Ledger(cap: 0.0001m));
        Assert.Equal(TaskOutcomeKind.Escalated, outcome.Kind);
        Assert.Equal(EscalationReason.BudgetReached, outcome.Escalation?.Reason);
        Assert.Equal(0, model.Calls);
    }

    [Fact]
    public async Task Refusal_BecomesEscalation()
    {
        var model = new FakeModel([Usage(10, 1)]) { Finish = ChatFinishReason.ContentFilter };
        var outcome = await Run(model, Ledger());
        Assert.Equal(EscalationReason.ContentFiltered, outcome.Escalation?.Reason);
    }

    [Fact]
    public async Task TruncatedAnswer_IsMarkedPartial()
    {
        var model = new FakeModel([new TextContent("început"), Usage(10, 4000)]) { Finish = ChatFinishReason.Length };
        Assert.Equal(TaskOutcomeKind.Partial, (await Run(model, Ledger())).Kind);
    }

    [Fact]
    public async Task Timeout_FailsAndRecordsWorstCase()
    {
        var ledger = Ledger();
        var outcome = await Run(new FakeModel([new TextContent("x")]) { Delay = TimeSpan.FromSeconds(30) }, ledger);
        Assert.Equal(TaskOutcomeKind.Failed, outcome.Kind);
        Assert.True(ledger.StageSpent >= ModelPricing.Cost(Settings.Model, 0, Settings.MaxOutputTokens));
    }

    [Fact]
    public async Task ApiError_DoesNotLeakMessage()
    {
        var model = new FakeModel([]) { Error = new InvalidOperationException("sk-ant-secret") };
        var outcome = await Run(model, Ledger());
        Assert.Equal(TaskOutcomeKind.Failed, outcome.Kind);
        Assert.DoesNotContain("sk-ant", outcome.Summary);
    }

    [Fact]
    public async Task RejectedRequest_IsNotCharged()
    {
        var error = new AnthropicUnauthorizedException(new HttpRequestException("401"))
        {
            StatusCode = System.Net.HttpStatusCode.Unauthorized,
            ResponseBody = ""
        };
        var ledger = Ledger();
        Assert.Equal(TaskOutcomeKind.Failed, (await Run(new FakeModel([]) { Error = error }, ledger)).Kind);
        Assert.Equal(0m, ledger.StageSpent);
    }

    [Fact]
    public async Task IterationLimit_StopsEndlessToolCalls()
    {
        var model = new FakeModel([Call("get_publish_history", []), Usage(10, 1)]) { RepeatLast = true };
        await Run(model, Ledger());
        Assert.InRange(model.Calls, 2, Settings.MaxIterations + 1);
    }

    [Fact]
    public void Ledger_KeepsSpendingBetweenRuns()
    {
        Ledger().Record(Settings.Model, 1_000_000, 0, false);
        Assert.Equal(0.50m, Ledger().StageSpent);
    }

    [Fact]
    public void Ledger_RefusesCorruptFile()
    {
        File.WriteAllText(_path, "nu e json\n");
        Assert.ThrowsAny<Exception>(() => Ledger());
    }

    [Fact]
    public async Task ToolException_BecomesStructuredError()
    {
        var tool = new LoggedFunction(
            AIFunctionFactory.Create(string () => throw new IOException("C:\\secret"), "broken"),
            _log.Add, TimeSpan.FromSeconds(5));
        var result = Assert.IsType<ToolResult<object>>(await tool.InvokeAsync());
        Assert.Equal("tool_error", result.ErrorCode);
        Assert.DoesNotContain(_log, l => l.Contains("secret"));
    }

    [Fact]
    public void Settings_RequireKeyAndHideIt()
    {
        Assert.NotEmpty(new AgentSettings().Validate());
        Assert.Empty(Settings.Validate());
        Assert.DoesNotContain("sk-x", new AgentSettings { ApiKey = "sk-x" }.ToString());
    }

    [Theory]
    [InlineData("claude-haiku-5-5", 100_000, 0, 0.01)]
    [InlineData("claude-haiku-5-5", 200_000, 0, 0.10)]
    [InlineData("claude-sonnet-5-5", 1_000_000, 100_000, 3)]
    public void Pricing_MatchesTable(string model, long input, long output, double usd) =>
        Assert.Equal((decimal)usd, ModelPricing.Cost(model, input, output));

    private static FunctionCallContent Call(string name, Dictionary<string, object?> args) =>
        new(Guid.NewGuid().ToString("N"), name, args);

    private static UsageContent Usage(long input, long output) =>
        new(new UsageDetails { InputTokenCount = input, OutputTokenCount = output });

    private sealed class FakeModel(params AIContent[][] replies) : IChatClient
    {
        public int Calls { get; private set; }
        public List<ChatMessage> LastMessages { get; private set; } = [];
        public ChatFinishReason Finish { get; init; } = ChatFinishReason.Stop;
        public TimeSpan Delay { get; init; }
        public Exception? Error { get; init; }
        public bool RepeatLast { get; init; }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastMessages = [.. messages];
            var index = Calls++;
            await Task.Delay(Delay, cancellationToken);
            if (Error is not null) throw Error;
            var reply = RepeatLast ? replies[^1] : replies[index];
            yield return new ChatResponseUpdate(ChatRole.Assistant, [.. reply]) { FinishReason = Finish };
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
