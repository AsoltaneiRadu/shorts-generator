namespace Arsenal.Rag;

public sealed record CorpusSource(string Title, IReadOnlyList<string> Aliases);

public sealed record SpecField(string Name, string Value);

/// <summary>Un articol la o revizie fixă, cu atribuirea cerută de licență.</summary>
public sealed record Article(
    string Title,
    string Url,
    long RevisionId,
    DateTimeOffset RevisionDate,
    string License,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<SpecField> Specs,
    string Text);

/// <summary>Fragmentul citat de agent. Variant este „unknown” când articolul nu o spune clar.</summary>
public sealed record Chunk(
    string Id, string Equipment, string Variant, string Section, string Text, string Url, long RevisionId)
{
    public const string UnknownVariant = "unknown";
}
