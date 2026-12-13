using Arsenal.Agent;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools;
using Arsenal.Tools.Media;
using Arsenal.Tools.Publishing;
using Arsenal.Tools.Rendering;

public sealed record YouTubeSettings(string ClientSecretPath, string ChannelId, string TokenFolder);

/// <summary>Leagă tools-urile agentului. Doar upload_youtube cere aprobare.</summary>
internal static class AgentTools
{
    private const string Credit = "Photos: Wikimedia Commons · Facts: Wikipedia";
    private const string DryChannel = "dry-run-channel";

    public static (AgentTool[] Tools, ApprovalGate Gate) Create(FactSearch search, MemoryStore memory, UserTurn turn, TaskContext context,
        Func<string, bool> confirm, Func<string, (bool, string)> human, YouTubeSettings youtube, bool dryRun)
    {
        var articles = WikipediaIngestor.LoadArticles(RagCommands.Articles);
        var chunks = RagCommands.Load().ToDictionary(c => c.Id);
        var guard = new FactGuard(chunks, [.. articles.SelectMany(a => a.Aliases.Append(a.Title))], search.Resolve);
        var (media, candidates, mediaStore) = MediaCommands.Create(search);
        IRenderer renderer = dryRun ? new DryRunRenderer(RenderCommand.Create()) : RenderCommand.Create();
        var render = new RenderShortTool(renderer, media, "work", () => Preferences.MaxSecondsOf(memory), Credit, guard, context);

        var plan = new UploadPlan("work", chunks, mediaStore, requireVideo: !dryRun);
        IVideoPublisher publisher = dryRun ? new DryRunPublisher(DryChannel) : new YouTubePublisher(youtube.ClientSecretPath, youtube.TokenFolder);
        var upload = new UploadTool(plan, memory, publisher, dryRun ? DryChannel : youtube.ChannelId, context,
            line => { Directory.CreateDirectory("data"); File.AppendAllText("data/upload.log", line + Environment.NewLine); });
        var calendar = new CalendarTool(memory, chunks.ContainsKey, () => DateTimeOffset.Now);
        return (
        [
            new(candidates.Create(), TimeSpan.FromMinutes(2)),
            new(new PublishHistoryTool(memory).Create(), TimeSpan.FromSeconds(10)),
            new(new SearchFactsTool(search, context).Create(), TimeSpan.FromSeconds(30)),
            new(media.Create(), TimeSpan.FromMinutes(3)),
            new(render.Create(), TimeSpan.FromMinutes(12)),
            new(upload.Create(), TimeSpan.FromMinutes(15), RequiresApproval: true),
            new(calendar.Create(), TimeSpan.FromSeconds(10)),
            new(new ManageMemoryTool(memory, turn, confirm).Create(), TimeSpan.FromMinutes(5))
        ], new ApprovalGate(plan, memory, human));
    }
}
