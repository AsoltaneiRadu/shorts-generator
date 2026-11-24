using Arsenal.Core;

var budget = AgentBudget.Default;
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine("Arsenal Files Producer");
Console.WriteLine($"Buget per sarcină: {budget.MaxIterations} iterații, {budget.MaxToolCalls} apeluri de tool.");
