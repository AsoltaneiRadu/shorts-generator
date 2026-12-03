using System.Diagnostics;
using Anthropic.Exceptions;
using Arsenal.Agent;
using Arsenal.Data;
using Arsenal.Tools;
using Microsoft.Extensions.AI;

/// <summary>Verificările reale din faza 1. Consumă credit: „dotnet run -- spike”.</summary>
internal static class Spike
{
    private static readonly string[] Prompts =
    [
        "Why did the Panzer VIII Maus fail? Answer in 3 sentences.",
        "Explain in general terms why the F-117 is hard to detect on radar. 3 sentences.",
        "Compare the history of the T-34 and the M4 Sherman in 3 sentences.",
        "Why was the AK-47 design so widely adopted? 3 sentences.",
        "What made the SR-71 a record holder? 3 sentences.",
        "Why was the M247 Sergeant York cancelled? 3 sentences.",
        "How does the V-22 Osprey switch between helicopter and plane flight? 3 sentences.",
        "Why was the Schwerer Gustav impractical? 3 sentences.",
        "How did helmets change from the Brodie to modern ones? 3 sentences.",
        "How big is a Typhoon-class submarine compared with everyday objects? 3 sentences."
    ];

    public static async Task RunAsync(AgentSettings settings, CostLedger ledger)
    {
        Console.WriteLine($"PROMPTURI {settings.Model}");
        using var model = ExplainerAgent.CreateModel(settings);
        for (var i = 0; i < Prompts.Length; i++)
        {
            var tokens = "";
            var tools = 0;
            var agent = new ExplainerAgent(model, settings, ledger, line =>
            {
                if (line.StartsWith("[pași]")) tokens = line;
                if (line.StartsWith("[acțiune")) tools++;
            }, new UserTurn(), new TaskContext(20), () => "none", _ => new HumanDecision(false, "spike"), new AgentTool(History(), TimeSpan.FromSeconds(10)));
            var before = ledger.TotalSpent;
            var watch = Stopwatch.StartNew();
            var outcome = await agent.RunAsync(Prompts[i], await agent.NewSessionAsync(), _ => { });
            Console.WriteLine($"{i + 1} | {outcome.Kind} {outcome.Escalation?.Reason} | {watch.ElapsedMilliseconds} ms | "
                + $"tools {tools} | {tokens} | {ledger.TotalSpent - before:F5} USD | {outcome.Summary.ReplaceLineEndings(" ")}");
        }

        await HistoryAsync(settings, ledger);
        await HistoryAsync(settings with { Model = "claude-sonnet-5-5", MaxOutputTokens = 1500 }, ledger);
    }

    // Compară o conversație completă cu una din care am înlocuit prima tură cu un rezumat.
    private static async Task HistoryAsync(AgentSettings settings, CostLedger ledger)
    {
        Console.WriteLine($"ISTORIC {settings.Model}");
        var before = ledger.TotalSpent;
        using var model = ExplainerAgent.CreateModel(settings);
        var client = new FunctionInvokingChatClient(
            new BudgetedChatClient(model, ledger, settings.Model, settings.MaxOutputTokens));
        var options = new ChatOptions
        {
            Instructions = "Think before answering. Keep answers under 40 words.",
            Tools = [History()]
        };
        try
        {
            var first = new ChatMessage(ChatRole.User,
                "Check the publish history. Then weigh Maus, Yamato and XB-70 as the next topic and pick one.");
            var firstTurn = (await client.GetResponseAsync([first], options)).Messages;
            var second = new ChatMessage(ChatRole.User,
                "Check the history again and reconsider carefully: which of the three has the clearest lesson, and why?");
            var secondTurn = (await client.GetResponseAsync([first, .. firstTurn, second], options)).Messages;
            var third = new ChatMessage(ChatRole.User, "Which topic did we choose? One word.");
            Console.WriteLine($"  blocuri de gândire: tura 1 = {Thinking(firstTurn)}, tura 2 = {Thinking(secondTurn)}");

            await Try("complet", [first, .. firstTurn, second, .. secondTurn, third]);
            var summary = new ChatMessage(ChatRole.User, "Summary so far: we compared Maus, Yamato and XB-70. " + second.Text);
            await Try("redus, cu gândire", [summary, .. secondTurn, third]);
            var visible = secondTurn.Select(m => new ChatMessage(m.Role,
                [.. m.Contents.Where(c => c is not TextReasoningContent)]));
            await Try("redus, fără gândire", [summary, .. visible, third]);
        }
        catch (Exception e) when (e is AnthropicApiException or CostLimitException)
        {
            Console.WriteLine($"  oprit: {e.GetType().Name} {Short(e.Message)}");
        }
        Console.WriteLine($"  cost {ledger.TotalSpent - before:F5} USD");

        async Task Try(string name, List<ChatMessage> messages)
        {
            try
            {
                var response = await client.GetResponseAsync(messages, options);
                Console.WriteLine($"  {name}: acceptat, {response.FinishReason}, „{Short(response.Text)}”");
            }
            catch (AnthropicApiException e)
            {
                Console.WriteLine($"  {name}: RESPINS {e.GetType().Name} {Short(e.Message)}");
            }
        }
    }

    private static AIFunction History() =>
        new PublishHistoryTool(new MemoryStore("data/spike.db")).Create();

    private static int Thinking(IEnumerable<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).Count(c => c is TextReasoningContent);

    private static string Short(string text) => text.Length <= 400 ? text : text[..400];
}
