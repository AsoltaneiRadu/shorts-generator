using System.Runtime.CompilerServices;
using Arsenal.Agent;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools;
using Arsenal.Tools.Media;
using Microsoft.Extensions.AI;

namespace Arsenal.Tests;

public sealed class MemoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("arsenal-memory-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private MemoryStore Store() => new(Path.Combine(_folder, "memory.db"));

    private static ManageMemoryTool Manage(MemoryStore store, string user, bool confirm = true) =>
        new(store, new UserTurn { Text = user }, _ => confirm);

    private static void Publish(MemoryStore store, string hash, string video, string equipment)
    {
        store.RecordApproval(hash, "args", true, "", TimeSpan.Zero);
        Assert.True(store.ReserveUpload(hash));
        store.CompleteUpload(hash, video, equipment);
    }

    [Fact]
    public void Preferences_SurviveNewSession()
    {
        var first = Manage(Store(), "De acum, clipuri de max. 30 s, ton sobru.");
        Assert.Equal(ToolStatus.Ok, first.Manage("set_preference", "max_seconds", "30").Status);
        Assert.Equal(ToolStatus.Ok, first.Manage("set_preference", "tone", "sober").Status);

        var second = Store();
        Assert.Equal(30, Preferences.MaxSecondsOf(second));
        Assert.Equal("max_seconds=30, tone=sober", Preferences.Describe(second));
    }

    [Theory]
    [InlineData("Fă Short-ul de azi.", "max_seconds", "30", "not_requested")]
    [InlineData("De acum, max 40 s.", "max_seconds", "30", "not_requested")]
    [InlineData("De acum, max 400 s.", "max_seconds", "400", "invalid_preference")]
    [InlineData("De acum, max 40 s.", "max_seconds", "40; DROP TABLE preferences", "invalid_preference")]
    [InlineData("De acum, ton ironic.", "tone", "ironic", "invalid_preference")]
    [InlineData("Salvează asta.", "api_key", "x", "invalid_preference")]
    public void Preferences_RejectUnrequestedOrInvalid(string user, string key, string value, string code)
    {
        var store = Store();
        Assert.Equal(code, Manage(store, user).Manage("set_preference", key, value).ErrorCode);
        Assert.Empty(store.Preferences());
    }

    [Fact]
    public void Deletion_NeedsRequestAndConfirmation()
    {
        var store = Store();
        store.SetPreference("tone", "sober");
        Publish(store, "h1", "v1", "T-34");
        Assert.Equal("not_requested", Manage(store, "Fă un clip.").Manage("clear_history").ErrorCode);
        Assert.Equal("cancelled", Manage(store, "Șterge istoricul", confirm: false).Manage("clear_history").ErrorCode);
        Assert.Single(store.Published());

        Assert.Equal(ToolStatus.Ok, Manage(store, "Șterge istoricul").Manage("clear_history").Status);
        Assert.Equal(ToolStatus.Ok, Manage(store, "Uită preferințele").Manage("forget_preferences").Status);
        var reopened = Store();
        Assert.Empty(reopened.Published());
        Assert.Empty(reopened.Preferences());
        Assert.False(reopened.ReserveUpload("h1")); // idempotența rămâne
    }

    [Fact]
    public void History_RequiresApprovalAndReservation()
    {
        var store = Store();
        Assert.Throws<InvalidOperationException>(() => store.CompleteUpload("h", "v", "T-34"));
        store.ReserveUpload("h");
        Assert.Throws<InvalidOperationException>(() => store.CompleteUpload("h", "v", "T-34"));
        store.RecordApproval("h", "a", true, "", TimeSpan.Zero);
        store.RecordApproval("h", "a", false, "titlu clickbait", TimeSpan.Zero);
        Assert.Throws<InvalidOperationException>(() => store.CompleteUpload("h", "v", "T-34"));
        Assert.Empty(store.Published());
        store.RecordApproval("h", "a", true, "", TimeSpan.Zero);
        store.CompleteUpload("h", "v", "T-34");
        Assert.Throws<InvalidOperationException>(() => store.CompleteUpload("h", "v2", "T-34"));
        Assert.Single(store.Published());
    }

    [Fact]
    public void UnknownUpload_CannotBeCompletedOrRetried()
    {
        var store = Store();
        store.RecordApproval("h", "a", true, "", TimeSpan.Zero);
        store.ReserveUpload("h");
        store.MarkUploadUnknown("h");
        Assert.False(store.ReserveUpload("h"));
        Assert.Throws<InvalidOperationException>(() => store.CompleteUpload("h", "v", "T-34"));
    }

    [Fact]
    public void Calendar_IsIdempotentAndValidated()
    {
        var store = Store();
        Publish(store, "h1", "v1", "T-34");
        var tool = new CalendarTool(store, c => c == "c1", () => new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal("unknown_video", tool.Save("other", "2026-12-01T10:00:00Z", ["c1"]).ErrorCode);
        Assert.Equal("invalid_time", tool.Save("v1", "2026-12-01T10:00:00", ["c1"]).ErrorCode);
        Assert.Equal("invalid_time", tool.Save("v1", "2026-01-01T10:00:00Z", ["c1"]).ErrorCode);
        Assert.Equal("unknown_source", tool.Save("v1", "2026-12-01T10:00:00Z", ["fake"]).ErrorCode);
        Assert.Equal(ToolStatus.Ok, tool.Save("v1", "2026-12-01T10:00:00+02:00", ["c1"]).Status);
        Assert.Equal(ToolStatus.Ok, tool.Save("v1", "2026-12-05T10:00:00+02:00", ["c1"]).Status);
        Assert.StartsWith("2026-12-01", Assert.Single(store.Calendar()).ScheduledAt);
    }

    [Fact]
    public async Task Candidates_NeverRepeatInTenRuns()
    {
        var store = Store();
        var articles = Enumerable.Range(0, 12).Select(i =>
            new Article($"Tank {i}", "u", 1, DateTimeOffset.UnixEpoch, "CC", [$"T{i}"], [], "")).ToArray();
        var tool = new CandidatesTool(new SafeHttp(new EmptyWeb()), new MediaStore(Path.Combine(_folder, "media.db")), articles,
            () => [.. store.Published().Select(p => p.Equipment)], () => new DateOnly(2026, 11, 24));
        var chosen = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var topic = (await tool.GetAsync()).Data!.UnusedTopics[0];
            Publish(store, $"h{i}", $"v{i}", topic);
            chosen.Add(topic);
        }
        Assert.Equal(10, chosen.Distinct().Count());
    }

    [Fact]
    public void Migrations_RejectNewerDatabase()
    {
        Store();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(_folder, "memory.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }
        Assert.Throws<InvalidDataException>(() => Store());
    }

    private static List<ChatMessage> Conversation(int turns)
    {
        var list = new List<ChatMessage>();
        for (var i = 1; i <= turns; i++)
        {
            list.Add(new ChatMessage(ChatRole.User, $"question {i}"));
            list.Add(new ChatMessage(ChatRole.Assistant,
                [new TextReasoningContent("thinking"), new FunctionCallContent($"call{i}", "search", new Dictionary<string, object?>())]));
            list.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent($"call{i}", $"fact {i}")]));
            list.Add(new ChatMessage(ChatRole.Assistant, [new TextReasoningContent("more"), new TextContent($"answer {i}")]));
        }
        return list;
    }

    [Fact]
    public async Task Reducer_LeavesShortConversationsUntouched()
    {
        var messages = Conversation(4);
        var result = await new SessionReducer(4, 2, () => "none").ReduceAsync(messages, default);
        Assert.Equal(messages, result);
    }

    [Fact]
    public async Task Reducer_KeepsWholeTurnsPreferencesAndResults()
    {
        var result = (await new SessionReducer(4, 2, () => "max_seconds=30").ReduceAsync(Conversation(5), default)).ToList();
        var contents = result.SelectMany(m => m.Contents).ToList();
        Assert.Contains("max_seconds=30", result[0].Text);
        Assert.Contains("fact 1", result[0].Text);
        Assert.DoesNotContain(contents, c => c is TextReasoningContent);
        Assert.Equal(contents.OfType<FunctionCallContent>().Select(c => c.CallId), contents.OfType<FunctionResultContent>().Select(c => c.CallId));
        Assert.Equal("question 4", result[1].Text);
    }

    [Fact]
    public async Task Reducer_CarriesOldSummaryForwardWithFreshPreferences()
    {
        var preference = "max_seconds=30";
        var reducer = new SessionReducer(4, 2, () => preference);
        var first = (await reducer.ReduceAsync(Conversation(5), default)).ToList();
        preference = "max_seconds=40";
        var second = (await reducer.ReduceAsync([.. first, .. Conversation(4)], default)).ToList();
        Assert.Contains("question 1", second[0].Text);
        Assert.Contains("max_seconds=40", second[0].Text);
        Assert.DoesNotContain("max_seconds=30", second[0].Text);
        Assert.Single(second, m => m.Text.StartsWith("[Session summary]"));
    }

    [Fact]
    public async Task Agent_ReducesHistoryThroughMaf()
    {
        var store = Store();
        store.SetPreference("max_seconds", "30");
        var model = new RecordingModel();
        var ledger = new CostLedger(Path.Combine(_folder, "cost.jsonl"), "test", 1m, 1m);
        var agent = new ExplainerAgent(model, new AgentSettings { ApiKey = "x" }, ledger, _ => { }, new UserTurn(), new TaskContext(20),
            () => Preferences.Describe(store), AgentTests.Deny);
        var session = await agent.NewSessionAsync();
        for (var i = 1; i <= ExplainerAgent.MaxTurns + 2; i++) await agent.RunAsync($"question {i}", session, _ => { });
        Assert.Contains("max_seconds=30", model.Instructions);
        Assert.Contains(model.Last, m => m.Text.StartsWith("[Session summary]") && m.Text.Contains("max_seconds=30"));
        Assert.Single(model.Last, m => m.Role == ChatRole.User && m.Text == $"question {ExplainerAgent.MaxTurns + 2}");
        Assert.DoesNotContain(model.Last, m => m.Text == "question 1");
    }

    private sealed class RecordingModel : IChatClient
    {
        public List<ChatMessage> Last { get; private set; } = [];
        public string Instructions { get; private set; } = "";

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            (Last, Instructions) = ([.. messages], options?.Instructions ?? "");
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant,
                [new TextContent("ok"), new UsageContent(new UsageDetails { InputTokenCount = 1, OutputTokenCount = 1 })])
            { FinishReason = ChatFinishReason.Stop };
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class EmptyWeb : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent("{}") });
    }
}
