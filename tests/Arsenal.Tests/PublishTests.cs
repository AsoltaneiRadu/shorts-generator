using System.Runtime.CompilerServices;
using System.Text.Json;
using Arsenal.Agent;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools;
using Arsenal.Tools.Publishing;
using Microsoft.Extensions.AI;

namespace Arsenal.Tests;

public sealed class PublishTests : IDisposable
{
    private const string RenderId = "0123456789abcdef0123456789abcdef";
    private const string Channel = "UC-test";
    private readonly string _folder = Directory.CreateTempSubdirectory("arsenal-publish-").FullName;
    private readonly MemoryStore _memory;
    private readonly MediaStore _media;
    private readonly UploadPlan _plan;
    private readonly FakePublisher _publisher = new();
    private readonly TaskContext _context = new(20);

    public PublishTests()
    {
        _memory = new MemoryStore(Path.Combine(_folder, "memory.db"));
        _media = new MediaStore(Path.Combine(_folder, "media.db"));
        _media.Save(new MediaRecord("commons-1", "T-34", "T-34.jpg", "Ann", "CC BY 2.0", "https://license", "https://page", "x", "image"));
        var work = Path.Combine(_folder, "work");
        var render = Path.Combine(work, RenderId);
        Directory.CreateDirectory(render);
        File.WriteAllText(Path.Combine(render, "video.mp4"), "video");
        new RenderRecord(RenderId, "T-34", Path.Combine(render, "video.mp4"), 25, "sha", ["commons-1"], ["c1"],
            ["search_military_facts", "render_short"]).Save(render);
        var chunks = new Dictionary<string, Chunk> { ["c1"] = new("c1", "T-34", "unknown", "Specs", "weight: 26.5 t", "https://en.wikipedia.org/wiki/T-34", 42) };
        _plan = new UploadPlan(work, chunks, _media);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static UploadRequest Request(string title = "Why the T-34 mattered #Shorts") =>
        new(RenderId, title, "A short history of a famous tank.", ["T-34", "history"], null);

    private readonly List<string> _uploadLog = [];

    private UploadTool Tool(string channel = Channel) => new(_plan, _memory, _publisher, channel, _context, _uploadLog.Add);

    private ApprovalGate Gate(bool approve, string reason = "ok") => new(_plan, _memory, _ => (approve, reason));

    [Fact]
    public async Task Upload_WithoutApproval_NeverCallsYouTube()
    {
        Assert.Equal("not_approved", (await Tool().UploadAsync(Request(), default)).ErrorCode);
        Assert.Equal((0, 0), (_publisher.ChannelCalls, _publisher.Uploads.Count));
    }

    [Fact]
    public async Task Upload_AfterApproval_IsPrivateAttributedAndRecorded()
    {
        Assert.Equal(GateDecision.Approved, Gate(true).Decide(Request()).Decision);
        var result = await Tool().UploadAsync(Request(), default);
        Assert.Equal(("private", "vid-1"), (result.Data!.Privacy, result.Data.VideoId));
        var description = Assert.Single(_publisher.Uploads).Description;
        Assert.Contains("https://en.wikipedia.org/wiki/T-34 (revision 42, CC BY-SA 4.0)", description);
        Assert.Contains("\"T-34.jpg\" by Ann, CC BY 2.0", description);
        Assert.Contains(UploadPlan.Disclosure, description);
        Assert.Equal("T-34", Assert.Single(_memory.Published()).Equipment);
        Assert.Equal("vid-1", _context.VideoId);
    }

    [Fact]
    public async Task ApprovalIsBoundToArguments()
    {
        Gate(true).Decide(Request());
        Assert.Equal("not_approved", (await Tool().UploadAsync(Request("A different title #Shorts"), default)).ErrorCode);
        Assert.Empty(_publisher.Uploads);
    }

    [Fact]
    public void Rejection_IsRecordedAndSameArgumentsAreRejectedWithoutAskingAgain()
    {
        Assert.Equal(GateDecision.Rejected, Gate(false, "titlu prea clickbait").Decide(Request()).Decision);
        var asked = false;
        var again = new ApprovalGate(_plan, _memory, _ => { asked = true; return (true, ""); }).Decide(Request());
        Assert.Equal(GateDecision.AutoRejected, again.Decision);
        Assert.Contains("titlu prea clickbait", again.Reason);
        Assert.False(asked);
        Assert.Equal((0, 1), (_memory.Metrics().Approved, _memory.Metrics().Rejected));
    }

    [Fact]
    public void Rejection_WithoutReason_GetsOne() =>
        Assert.Equal("respins fără motiv", Gate(false, " ").Decide(Request()).Reason);

    [Fact]
    public void Gate_RejectsUnknownRenderAndBadMetadata()
    {
        Assert.Equal(GateDecision.Invalid, Gate(true).Decide(Request() with { RenderId = "../../secret" }).Decision);
        Assert.Equal(GateDecision.Invalid, Gate(true).Decide(Request(new string('x', 101))).Decision);
        Assert.Equal(GateDecision.Invalid, Gate(true).Decide(Request("<script>")).Decision);
        Assert.Equal(GateDecision.Invalid, Gate(true).Decide(null).Decision);
    }

    [Fact]
    public async Task SameVideo_IsUploadedOnlyOnce()
    {
        Gate(true).Decide(Request());
        await Tool().UploadAsync(Request(), default);
        Gate(true).Decide(Request("Second try #Shorts"));
        Assert.Equal("upload_state_unknown", (await Tool().UploadAsync(Request("Second try #Shorts"), default)).ErrorCode);
        Assert.Single(_publisher.Uploads);
    }

    [Fact]
    public async Task InterruptedUpload_IsUnknownAndNeverRetried()
    {
        _publisher.Fail = new TimeoutException();
        Gate(true).Decide(Request());
        Assert.Equal("upload_state_unknown", (await Tool().UploadAsync(Request(), default)).ErrorCode);
        _publisher.Fail = null;
        Gate(true).Decide(Request("Retry #Shorts"));
        Assert.Equal("upload_state_unknown", (await Tool().UploadAsync(Request("Retry #Shorts"), default)).ErrorCode);
        Assert.Empty(_memory.Published());
        Assert.Equal(EscalationReason.UploadStateUnknown, Blocking("upload_state_unknown"));
    }

    [Fact]
    public async Task DryRun_SaysNothingWasUploaded()
    {
        Gate(true).Decide(Request());
        var result = await new UploadTool(_plan, _memory, new DryRunPublisher(Channel), Channel, _context).UploadAsync(Request(), default);
        Assert.Equal("simulated", result.Data!.Privacy);
        Assert.Contains("nothing was uploaded", result.Data.Url);
    }

    [Fact]
    public async Task InterruptedUpload_LogsRealErrorButHidesItFromModel()
    {
        _publisher.Fail = new HttpRequestException("quotaExceeded: C:\\secret\\path");
        Gate(true).Decide(Request());
        var result = await Tool().UploadAsync(Request(), default);
        Assert.Contains("quotaExceeded", Assert.Single(_uploadLog));
        Assert.DoesNotContain("quotaExceeded", result.Message);
        Assert.Contains("upload-reset", result.Message);
    }

    [Fact]
    public async Task ResetAfterManualCheck_AllowsOneNewAttempt()
    {
        _publisher.Fail = new TimeoutException();
        Gate(true).Decide(Request());
        await Tool().UploadAsync(Request(), default);
        Assert.Single(_memory.UnknownUploads());

        Assert.True(_memory.ResetUnknownUpload("sha"));
        Assert.Empty(_memory.UnknownUploads());
        _publisher.Fail = null;
        Gate(true).Decide(Request("Retry #Shorts"));
        Assert.Equal(ToolStatus.Ok, (await Tool().UploadAsync(Request("Retry #Shorts"), default)).Status);
        Assert.False(_memory.ResetUnknownUpload("sha")); // un upload reușit nu se mai poate debloca
    }

    [Fact]
    public async Task WrongChannel_StopsBeforeUpload()
    {
        Gate(true).Decide(Request());
        Assert.Equal("wrong_channel", (await Tool("UC-other").UploadAsync(Request(), default)).ErrorCode);
        Assert.Equal("channel_not_configured", (await Tool("").UploadAsync(Request(), default)).ErrorCode);
        Assert.Empty(_publisher.Uploads);
    }

    private static EscalationReason? Blocking(string code)
    {
        var context = new TaskContext(20);
        context.Add(new ToolStep(UploadTool.Name, code, "x"));
        return context.Blocking()?.Reason;
    }

    // S4 cap-coadă prin mecanismul nativ MAF: respingere cu motiv, repropunere, aprobare, un singur upload.
    [Fact]
    public async Task Agent_RejectionReasonReachesModel_ThenChangedProposalIsUploaded()
    {
        var model = new ScriptedModel(
            Call(Request("You won't BELIEVE this tank #Shorts")),
            Call(Request("Why the T-34 mattered #Shorts")),
            [new TextContent("Încărcat privat.")]);
        var asked = new List<string>();
        var gate = new ApprovalGate(_plan, _memory, view =>
        {
            asked.Add(view);
            return view.Contains("BELIEVE") ? (false, "titlu prea clickbait") : (true, "aprobat");
        });
        var log = new List<string>();
        var agent = new ExplainerAgent(model, new AgentSettings { ApiKey = "x" },
            new CostLedger(Path.Combine(_folder, "cost.jsonl"), "test", 1m, 1m), log.Add, new UserTurn(), _context, () => "none",
            call => gate.Decide(ApprovalGate.Read(call)) is var r ? new HumanDecision(r.Decision == GateDecision.Approved, r.Reason) : null!,
            new AgentTool(Tool().Create(), TimeSpan.FromSeconds(10), RequiresApproval: true));

        var outcome = await agent.RunAsync("Urcă clipul", await agent.NewSessionAsync(), _ => { });

        Assert.Equal(2, asked.Count);
        Assert.Equal(TaskOutcomeKind.Completed, outcome.Kind);
        Assert.Equal("Why the T-34 mattered #Shorts", Assert.Single(_publisher.Uploads).Title);
        var rejected = model.Seen.SelectMany(m => m.Contents).OfType<FunctionResultContent>().First();
        Assert.Contains("titlu prea clickbait", JsonSerializer.Serialize(rejected.Result));
        Assert.Equal((1, 1), (_memory.Metrics().Approved, _memory.Metrics().Rejected));
    }

    [Fact]
    public async Task Agent_StopsAfterRejectionWithoutNewProposal()
    {
        var model = new ScriptedModel(Call(Request()), [new TextContent("Am înțeles.")]);
        var agent = new ExplainerAgent(model, new AgentSettings { ApiKey = "x" },
            new CostLedger(Path.Combine(_folder, "cost.jsonl"), "test", 1m, 1m), _ => { }, new UserTurn(), _context, () => "none",
            _ => new HumanDecision(false, "nu acum"),
            new AgentTool(Tool().Create(), TimeSpan.FromSeconds(10), RequiresApproval: true));
        var outcome = await agent.RunAsync("Urcă", await agent.NewSessionAsync(), _ => { });
        Assert.Equal(EscalationReason.ApprovalRejected, outcome.Escalation?.Reason);
        Assert.Empty(_publisher.Uploads);
    }

    private static AIContent[] Call(UploadRequest request) =>
        [new FunctionCallContent(Guid.NewGuid().ToString("N"), UploadTool.Name,
            new Dictionary<string, object?> { ["request"] = JsonSerializer.SerializeToElement(request, JsonSerializerOptions.Web) })];

    private sealed class FakePublisher : IVideoPublisher
    {
        public int ChannelCalls { get; private set; }
        public List<VideoMetadata> Uploads { get; } = [];
        public Exception? Fail { get; set; }

        public Task<IReadOnlyList<string>> MyChannelsAsync(CancellationToken cancellationToken)
        {
            ChannelCalls++;
            return Task.FromResult<IReadOnlyList<string>>([Channel]);
        }

        public Task<string> UploadPrivateAsync(string path, VideoMetadata metadata, CancellationToken cancellationToken)
        {
            if (Fail is not null) throw Fail;
            Uploads.Add(metadata);
            return Task.FromResult($"vid-{Uploads.Count}");
        }
    }

    private sealed class ScriptedModel(params AIContent[][] replies) : IChatClient
    {
        private int _calls;
        public List<ChatMessage> Seen { get; } = [];

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Seen.AddRange(messages);
            await Task.Yield();
            var reply = replies[Math.Min(_calls++, replies.Length - 1)];
            yield return new ChatResponseUpdate(ChatRole.Assistant,
                [.. reply, new UsageContent(new UsageDetails { InputTokenCount = 1, OutputTokenCount = 1 })])
            { FinishReason = ChatFinishReason.Stop };
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
