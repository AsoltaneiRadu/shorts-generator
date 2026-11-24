using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using Arsenal.Core;
using Arsenal.Tools;
using Arsenal.Tools.Rendering;
using Microsoft.Extensions.AI;

namespace Arsenal.Agent;

/// <summary>
/// Învelește un tool: numără apelul în buget, îl loghează, aplică timeout și transformă excepțiile în rezultat.
/// </summary>
public sealed class LoggedFunction(AIFunction inner, Action<string> log, TimeSpan timeout, TaskContext context) : DelegatingAIFunction(inner)
{
    private const int MaxLogLength = 500;
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        if (!context.TryUseTool())
        {
            log($"[buget] {Name} refuzat: limita de apeluri a fost atinsă");
            StopLoop();
            return ToolResult<object>.Fail("budget_reached", "Limita de apeluri de tool a fost atinsă.");
        }
        var watch = Stopwatch.StartNew();
        log($"[acțiune {context.Steps.Count + 1}] {Name} {Short(Text(arguments.ToDictionary(a => a.Key, a => a.Value)))}");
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
        catch (Exception e) when (e is ArgumentException or JsonException)
        {
            result = ToolResult<object>.Fail("invalid_arguments", $"Argumente invalide pentru {Name}.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Mesajul excepției poate conține căi sau chei, deci modelul și logul primesc doar tipul.
            result = ToolResult<object>.Fail("tool_error", $"{Name} a eșuat ({e.GetType().Name}).");
        }
        var text = Text(result);
        var (code, message) = ReadError(text);
        context.Add(new ToolStep(Name, code, message));
        log($"[observație] {Name} {watch.ElapsedMilliseconds} ms {Short(text)}");
        // După mai multe verificări eșuate nu mai lăsăm modelul să încerce: decide omul.
        if (context.FactFailures >= RenderLimits.MaxFactFailures) StopLoop();
        return result;
    }

    private static void StopLoop()
    {
        if (FunctionInvokingChatClient.CurrentContext is { } call) call.Terminate = true;
    }

    private static (string? Code, string? Message) ReadError(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return (null, null);
        string? code = null, message = null;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name.Equals("errorCode", StringComparison.OrdinalIgnoreCase)) code = property.Value.GetString();
            if (property.Name.Equals("message", StringComparison.OrdinalIgnoreCase)) message = property.Value.GetString();
        }
        return (code, message);
    }

    private static string Text(object? value) => JsonSerializer.Serialize(value, Json);
    private static string Short(string text) => text.Length <= MaxLogLength ? text : text[..MaxLogLength] + "…";
}
