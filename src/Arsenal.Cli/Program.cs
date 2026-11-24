using System.Text;
using Arsenal.Agent;
using Arsenal.Core;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var config = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true)
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables("ARSENAL_")
    .Build();

var defaults = new AgentSettings();
var settings = defaults with
{
    ApiKey = config["Anthropic:ApiKey"] ?? "",
    Model = config["Anthropic:Model"] ?? defaults.Model,
    MaxIterations = config.GetValue("Agent:MaxIterations", defaults.MaxIterations),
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

using var model = ExplainerAgent.CreateModel(settings);
var agent = new ExplainerAgent(model, settings, ledger, line => Console.WriteLine($"\n{line}"));
var session = await agent.NewSessionAsync();

Console.WriteLine($"Arsenal Files · {settings.Model} · cheltuit {ledger.TotalSpent:F4} USD · „exit” pentru ieșire");
while (true)
{
    Console.Write("\n> ");
    var prompt = Console.ReadLine();
    if (prompt is null || prompt.Trim() == "exit") return 0;
    if (string.IsNullOrWhiteSpace(prompt)) continue;

    var outcome = await agent.RunAsync(prompt, session, Console.Write);
    Console.WriteLine();
    if (outcome.Kind != TaskOutcomeKind.Completed)
    {
        Console.WriteLine($"[{outcome.Kind}] {outcome.Escalation?.Missing ?? outcome.Summary}");
        if (outcome.Escalation is { } escalation)
            Console.WriteLine($"Opțiuni: {string.Join("; ", escalation.Options)}");
    }
    Console.WriteLine($"[cost] etapă {ledger.StageSpent:F4} / {settings.StageCapUsd:F2} USD, total {ledger.TotalSpent:F4}");
}
