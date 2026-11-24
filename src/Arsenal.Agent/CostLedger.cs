using System.Text.Json;

namespace Arsenal.Agent;

public sealed class CostLimitException(string message) : Exception(message);

public sealed record CostEntry(
    DateTimeOffset At, string Stage, string Model, long InputTokens, long OutputTokens, decimal Usd, bool Estimated);

/// <summary>Registru local de cost (JSONL). Nu vede consumul făcut de alte programe cu aceeași cheie.</summary>
public sealed class CostLedger
{
    private readonly string _path;
    private readonly string _stage;
    private readonly decimal _stageCap;
    private readonly decimal _totalCap;
    private readonly List<CostEntry> _entries = [];

    public CostLedger(string path, string stage, decimal stageCap, decimal totalCap)
    {
        (_path, _stage, _stageCap, _totalCap) = (path, stage, stageCap, totalCap);
        if (!File.Exists(path)) return;
        // Un registru ilizibil oprește programul: altfel plafonul ar porni de la zero.
        foreach (var line in File.ReadLines(path).Where(l => l.Length > 0))
            _entries.Add(JsonSerializer.Deserialize<CostEntry>(line)
                ?? throw new InvalidDataException("Rând invalid în registrul de cost."));
    }

    public decimal StageSpent => _entries.Where(e => e.Stage == _stage).Sum(e => e.Usd);
    public decimal TotalSpent => _entries.Sum(e => e.Usd);

    /// <summary>Verifică înainte de apel dacă cel mai scump rezultat posibil încape în plafoane.</summary>
    public void EnsureCanSpend(decimal worstCase)
    {
        if (StageSpent + worstCase > _stageCap)
            throw new CostLimitException($"Plafonul etapei {_stage} ar fi depășit ({StageSpent:F4} din {_stageCap:F2} USD).");
        if (TotalSpent + worstCase > _totalCap)
            throw new CostLimitException($"Plafonul total ar fi depășit ({TotalSpent:F4} din {_totalCap:F2} USD).");
    }

    public void Record(string model, long inputTokens, long outputTokens, bool estimated)
    {
        var entry = new CostEntry(DateTimeOffset.UtcNow, _stage, model, inputTokens, outputTokens,
            ModelPricing.Cost(model, inputTokens, outputTokens), estimated);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        File.AppendAllText(_path, JsonSerializer.Serialize(entry) + "\n");
        _entries.Add(entry);
    }
}
