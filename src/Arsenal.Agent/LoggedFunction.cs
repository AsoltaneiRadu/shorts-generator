using System.Diagnostics;
using System.Text.Json;
using Arsenal.Core;
using Microsoft.Extensions.AI;

namespace Arsenal.Agent;

/// <summary>Învelește un tool: îi loghează apelul, aplică timeout și transformă excepțiile în rezultat.</summary>
public sealed class LoggedFunction(AIFunction inner, Action<string> log, TimeSpan timeout) : DelegatingAIFunction(inner)
{
    private const int MaxLogLength = 500;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        log($"[tool] {Name} {Short(JsonSerializer.Serialize(arguments.ToDictionary(a => a.Key, a => a.Value)))}");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        object? result;
        try
        {
            result = await base.InvokeCoreAsync(arguments, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            result = ToolResult<object>.Fail("timeout", $"{Name} nu a răspuns la timp.", retryable: true);
        }
        catch (ArgumentException)
        {
            result = ToolResult<object>.Fail("invalid_arguments", $"Argumente invalide pentru {Name}.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Mesajul excepției poate conține căi sau chei, deci modelul și logul primesc doar tipul.
            result = ToolResult<object>.Fail("tool_error", $"{Name} a eșuat ({e.GetType().Name}).");
        }
        log($"[rezultat] {Name} {watch.ElapsedMilliseconds} ms {Short(JsonSerializer.Serialize(result))}");
        return result;
    }

    private static string Short(string text) => text.Length <= MaxLogLength ? text : text[..MaxLogLength] + "…";
}
