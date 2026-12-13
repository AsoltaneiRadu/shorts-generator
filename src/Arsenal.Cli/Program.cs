using System.Text;
using Arsenal.Agent;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Tools;
using Arsenal.Tools.Publishing;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var config = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true)
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables("ARSENAL_")
    .Build();

// Comenzile pentru corpus sunt locale, deci nu cer cheie.
switch (args)
{
    case ["ingest"]:
        await RagCommands.IngestAsync();
        return 0;
    case ["model"]:
        await RagCommands.DownloadModelAsync();
        return 0;
    case ["index"]:
        RagCommands.Index();
        return 0;
    case ["rag-check", var set]:
        return RagCommands.Evaluate(set, checkOnly: true);
    case ["rag-eval", var set]:
        return RagCommands.Evaluate(set, checkOnly: false);
    case ["render", var folder]:
        return await RenderCommand.RunAsync(folder);
    case ["media", var equipment]:
        return await MediaCommands.SearchAsync(equipment);
    case ["candidates", var start, var days]:
        return await MediaCommands.CandidatesAsync(start, int.Parse(days));
    case ["upload-reset"]:
        return UploadReset(new MemoryStore("data/memory.db"));
    case ["metrics"]:
        var metrics = new MemoryStore("data/memory.db").Metrics();
        Console.WriteLine($"Aprobări: {metrics.Approved}, respingeri: {metrics.Rejected} ({metrics.RejectionRate:P0}), "
            + $"așteptare mediană {metrics.MedianWaitSeconds:F0} s, maximă {metrics.MaxWaitSeconds:F0} s");
        return 0;
    case ["search", var query]:
        RagCommands.Search(query);
        return 0;
}

var defaults = new AgentSettings();
var settings = defaults with
{
    ApiKey = config["Anthropic:ApiKey"] ?? "",
    Model = config["Anthropic:Model"] ?? defaults.Model,
    MaxIterations = config.GetValue("Agent:MaxIterations", defaults.MaxIterations),
    MaxToolCalls = config.GetValue("Agent:MaxToolCalls", defaults.MaxToolCalls),
    CostStage = config["Cost:Stage"] ?? defaults.CostStage,
    StageCapUsd = config.GetValue("Cost:StageCapUsd", defaults.StageCapUsd),
    TotalCapUsd = config.GetValue("Cost:TotalCapUsd", defaults.TotalCapUsd)
};

var errors = settings.Validate();
if (errors.Count > 0)
{
    foreach (var error in errors) Console.Error.WriteLine($"Configurare: {error}");
    return 1;
}

// Cale fixă, ca plafonul să nu depindă de folderul din care pornește programul.
var ledgerPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArsenalFiles", "cost.jsonl");
var ledger = new CostLedger(ledgerPath, settings.CostStage, settings.StageCapUsd, settings.TotalCapUsd);
if (args is ["spike"])
{
    await Spike.RunAsync(settings, ledger);
    return 0;
}
if (args is ["rag-answers", var answerSet])
    return await RagAnswers.RunAsync(answerSet, settings, ledger);

using var model = ExplainerAgent.CreateModel(settings);
var (embedder, search) = RagCommands.Open();
using var _ = embedder;
var dryRun = args.Contains("--dry-run");
// Dry-run are memorie separată: un upload simulat nu intră în istoricul real.
var memory = new MemoryStore(dryRun ? "data/memory-dry.db" : "data/memory.db");
var turn = new UserTurn();
var context = new TaskContext(settings.MaxToolCalls);
var youtube = new YouTubeSettings(
    config["Youtube:ClientSecretPath"] ?? "",
    config["Youtube:ChannelId"] ?? "",
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArsenalFiles", "youtube-token"));
var (tools, gate) = AgentTools.Create(search, memory, turn, context, Confirm, AskHuman, youtube, dryRun);
var agent = new ExplainerAgent(model, settings, ledger, line => Console.WriteLine($"\n{line}"), turn, context,
    () => Preferences.Describe(memory), call =>
    {
        var result = gate.Decide(ApprovalGate.Read(call));
        if (result.Decision is GateDecision.AutoRejected or GateDecision.Invalid)
            Console.WriteLine($"\n[aprobare] respins automat: {result.Reason}");
        return new HumanDecision(result.Decision == GateDecision.Approved, result.Reason);
    }, tools);
var session = await agent.NewSessionAsync();

Console.WriteLine($"Preferințe: {Preferences.Describe(memory)}{(dryRun ? " · dry-run" : "")}");
Console.WriteLine($"Arsenal Files · {settings.Model} · cheltuit {ledger.TotalSpent:F4} USD · „exit” pentru ieșire");
while (true)
{
    Console.Write("\n> ");
    var prompt = Console.ReadLine();
    if (prompt is null || prompt.Trim() == "exit") return 0;
    if (string.IsNullOrWhiteSpace(prompt)) continue;

    var outcome = await agent.RunAsync(prompt, session, Console.Write);
    memory.LogTask(prompt, outcome.Kind.ToString(), context.Steps.Count);
    Console.WriteLine();
    if (outcome.Kind != TaskOutcomeKind.Completed)
    {
        Console.WriteLine($"[{outcome.Kind}] {outcome.Escalation?.Missing ?? outcome.Summary}");
        if (outcome.Escalation is { } escalation)
            Console.WriteLine($"Încercat: {string.Join(", ", escalation.Attempted)}\nOpțiuni: {string.Join("; ", escalation.Options)}");
    }
    Console.WriteLine($"[cost] etapă {ledger.StageSpent:F4} / {settings.StageCapUsd:F2} USD, total {ledger.TotalSpent:F4}");
}

// Confirmarea o dă omul direct în consolă; modelul nu o poate da.
static bool Confirm(string question)
{
    Console.Write($"\n{question} Scrie „da” pentru confirmare: ");
    return Console.ReadLine()?.Trim().ToLowerInvariant() == "da";
}

// Omul vede tot ce se publică și decide în consolă; respingerea cere un motiv, care ajunge la agent.
static (bool, string) AskHuman(string view)
{
    Console.WriteLine($"\n{view}");
    Console.Write("Scrie „aprob” pentru upload privat, altfel motivul respingerii: ");
    var answer = Console.ReadLine()?.Trim() ?? "";
    if (answer.Equals("aprob", StringComparison.OrdinalIgnoreCase)) return (true, "aprobat");
    while (answer.Length == 0)
    {
        Console.Write("Motivul este obligatoriu: ");
        // Fără consolă (intrare închisă), respingerea rămâne cu un motiv explicit.
        answer = Console.ReadLine()?.Trim() ?? "respins: consolă închisă";
    }
    return (false, answer);
}

// Deblochează un upload întrerupt, doar după ce omul a verificat în YouTube Studio.
static int UploadReset(MemoryStore memory)
{
    var unknown = memory.UnknownUploads();
    if (unknown.Count == 0)
    {
        Console.WriteLine("Nu există upload-uri întrerupte.");
        return 0;
    }
    foreach (var (sha, at) in unknown)
    {
        Console.WriteLine($"\nUpload întrerupt la {at}, video SHA-256 {sha[..Math.Min(12, sha.Length)]}…");
        Console.WriteLine("Verifică în YouTube Studio → Conținut. Dacă există un clip blocat la procesare, șterge-l întâi.");
        Console.Write("Scrie „da” dacă ai verificat și vrei să permiți o nouă încercare: ");
        if (Console.ReadLine()?.Trim().ToLowerInvariant() == "da" && memory.ResetUnknownUpload(sha))
            Console.WriteLine("Deblocat. Următorul upload va cere din nou aprobarea ta.");
        else
            Console.WriteLine("Neschimbat.");
    }
    return 0;
}
