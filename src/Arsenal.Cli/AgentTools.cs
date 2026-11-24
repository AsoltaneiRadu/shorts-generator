using Arsenal.Agent;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools;
using Arsenal.Tools.Media;
using Arsenal.Tools.Rendering;

/// <summary>Leagă tools-urile agentului. Upload-ul și calendarul vin în faza 7.</summary>
internal static class AgentTools
{
    private const string Credit = "Photos: Wikimedia Commons · Facts: Wikipedia";

    public static AgentTool[] Create(
        FactSearch search, MemoryStore memory, UserTurn turn, TaskContext context, Func<string, bool> confirm, bool dryRun)
    {
        var articles = WikipediaIngestor.LoadArticles(RagCommands.Articles);
        var chunks = RagCommands.Load().ToDictionary(c => c.Id);
        var guard = new FactGuard(chunks, [.. articles.SelectMany(a => a.Aliases.Append(a.Title))], search.Resolve);
        var (media, candidates, _) = MediaCommands.Create(search);
        IRenderer renderer = dryRun ? new DryRunRenderer(RenderCommand.Create()) : RenderCommand.Create();
        var render = new RenderShortTool(renderer, media, "work", () => Preferences.MaxSecondsOf(memory), Credit, guard, context);
        return
        [
            new(candidates.Create(), TimeSpan.FromMinutes(2)),
            new(new PublishHistoryTool(memory).Create(), TimeSpan.FromSeconds(10)),
            new(new SearchFactsTool(search, context).Create(), TimeSpan.FromSeconds(30)),
            new(media.Create(), TimeSpan.FromMinutes(3)),
            new(render.Create(), TimeSpan.FromMinutes(12)),
            new(new ManageMemoryTool(memory, turn, confirm).Create(), TimeSpan.FromMinutes(5))
        ];
    }
}
