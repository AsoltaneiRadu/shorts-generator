using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic.Exceptions;
using Microsoft.Extensions.AI;

namespace Arsenal.Agent;

/// <summary>
/// Stă între function calling și model, deci vede fiecare apel plătit. Verifică plafonul înainte și
/// notează costul după. Dacă apelul eșuează fără date de consum, notează estimarea maximă;
/// excepție fac cererile respinse de server (4xx) înainte de orice răspuns.
/// </summary>
public sealed class BudgetedChatClient(IChatClient inner, CostLedger ledger, string model, int maxOutputTokens,
    Action<ChatOptions>? onCall = null)
    : DelegatingChatClient(inner)
{
    private const int RequestOverheadTokens = 1000;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var limited = Limit(options);
        onCall?.Invoke(limited);
        var estimate = EstimateInput(list, limited);
        ledger.EnsureCanSpend(ModelPricing.Cost(model, estimate, maxOutputTokens));
        UsageDetails? usage = null;
        var rejected = false;
        try
        {
            var response = await base.GetResponseAsync(list, limited, cancellationToken);
            usage = response.Usage;
            return response;
        }
        catch (Anthropic4xxException)
        {
            rejected = true;
            throw;
        }
        finally
        {
            if (!rejected) Record(usage, estimate);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var limited = Limit(options);
        onCall?.Invoke(limited);
        var estimate = EstimateInput(list, limited);
        ledger.EnsureCanSpend(ModelPricing.Cost(model, estimate, maxOutputTokens));
        UsageDetails? usage = null;
        var (started, finished, rejected) = (false, false, false);
        await using var stream = base.GetStreamingResponseAsync(list, limited, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                // C# nu permite yield într-un try cu catch, deci doar citirea stă aici.
                try
                {
                    if (!await stream.MoveNextAsync()) break;
                }
                catch (Anthropic4xxException) when (!started)
                {
                    rejected = true;
                    throw;
                }
                started = true;
                var update = stream.Current;
                foreach (var content in update.Contents.OfType<UsageContent>())
                    (usage ??= new UsageDetails()).Add(content.Details);
                yield return update;
            }
            finished = true;
        }
        finally
        {
            // Un stream întrerupt poate avea consum parțial raportat, deci nu ne bazăm pe el.
            if (!rejected) Record(finished ? usage : null, estimate);
        }
    }

    private ChatOptions Limit(ChatOptions? options)
    {
        var limited = options?.Clone() ?? new ChatOptions();
        limited.ModelId = model;
        limited.MaxOutputTokens = Math.Min(limited.MaxOutputTokens ?? maxOutputTokens, maxOutputTokens);
        return limited;
    }

    private void Record(UsageDetails? usage, long estimate)
    {
        if (usage?.InputTokenCount is { } input && usage.OutputTokenCount is { } output)
            ledger.Record(model, input, output, estimated: false);
        else
            ledger.Record(model, estimate, maxOutputTokens, estimated: true);
    }

    // Aproximare prudentă: un token la doi octeți de conținut, plus instrucțiuni și scheme de tools.
    private static long EstimateInput(IEnumerable<ChatMessage> messages, ChatOptions options)
    {
        long bytes = Size(options.Instructions);
        foreach (var content in messages.SelectMany(m => m.Contents))
            bytes += content switch
            {
                TextContent text => Size(text.Text),
                TextReasoningContent reasoning => Size(reasoning.Text) + Size(reasoning.ProtectedData),
                FunctionCallContent call => Size(JsonSerializer.Serialize(call.Arguments)),
                FunctionResultContent result => Size(JsonSerializer.Serialize(result.Result)),
                _ => 2000
            };
        foreach (var tool in (options.Tools ?? []).OfType<AIFunctionDeclaration>())
            bytes += Size(tool.Name) + Size(tool.Description) + Size(tool.JsonSchema.GetRawText());
        return bytes / 2 + RequestOverheadTokens;
    }

    private static int Size(string? text) => text is null ? 0 : System.Text.Encoding.UTF8.GetByteCount(text);
}
