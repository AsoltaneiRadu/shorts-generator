using Arsenal.Agent;
using Arsenal.Rag;
using Arsenal.Tools;

/// <summary>Rata răspunsurilor corecte pe setul RAG: întreabă agentul, apoi notează programatic. Consumă credit.</summary>
internal static class RagAnswers
{
    private const string Prompt = "Answer in one sentence, in English, and cite the chunkId you used: ";

    public static async Task<int> RunAsync(string set, AgentSettings settings, CostLedger ledger)
    {
        var questions = RagEval.Load($"eval/rag-{set}.json");
        if (set == "test" && questions.Any(q => !q.Verified))
        {
            Console.WriteLine("Setul de test nu rulează până nu e verificat integral.");
            return 1;
        }
        var chunks = RagCommands.Load().ToDictionary(c => c.Id);
        var (embedder, search) = RagCommands.Open();
        using var _ = embedder;
        using var model = ExplainerAgent.CreateModel(settings);
        var (correct, cited) = (0, 0);
        foreach (var q in questions)
        {
            // Sesiune nouă pentru fiecare întrebare și doar tool-ul de căutare: măsurăm RAG-ul, nu restul agentului.
            var context = new TaskContext(settings.MaxToolCalls);
            var agent = new ExplainerAgent(model, settings, ledger, _ => { }, new UserTurn(), context, () => "none",
                _ => new HumanDecision(false, "nu se publică în evaluare"),
                new AgentTool(new SearchFactsTool(search, context).Create(), TimeSpan.FromSeconds(30)));
            var outcome = await agent.RunAsync(Prompt + q.Question, await agent.NewSessionAsync(), _ => { });
            var reply = outcome.Summary;
            var (ok, cite) = (AnswerCheck.IsCorrect(q.Answer, reply), AnswerCheck.CitesDocument(reply, q.Document, chunks));
            if (ok) correct++;
            if (cite) cited++;
            Console.WriteLine($"{q.Id} corect {(ok ? "da" : "NU")} | citare {(cite ? "da" : "NU")} | {reply.ReplaceLineEndings(" ")[..Math.Min(160, reply.Length)]}");
        }
        Console.WriteLine($"Răspunsuri corecte: {correct}/{questions.Count} ({(double)correct / questions.Count:P0}); "
            + $"cu citare din documentul așteptat: {cited}/{questions.Count}; cost total până acum {ledger.TotalSpent:F4} USD");
        return 0;
    }
}
