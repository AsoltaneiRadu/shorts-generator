using System.Net;
using Arsenal.Core;
using Arsenal.Rag;
using Arsenal.Tools;

namespace Arsenal.Tests;

public sealed class RagTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("arsenal-rag-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Article Article(string text, params SpecField[] specs) =>
        new("M1 Abrams", "https://example.test", 7, DateTimeOffset.UnixEpoch, "CC BY-SA 4.0", [], specs, text);

    [Fact]
    public void Infobox_ReadsConvertLinksAndSkipsReferences()
    {
        var specs = InfoboxParser.Parse("""
            {{Infobox weapon
            | name = Tank
            | image = x.jpg
            | weight = M1: {{cvt|60|ST|t}}<ref name="a">{{Cite web|title=99}}</ref><br>M1A2: {{convert|73.6|ST}}
            | type = [[Main battle tank|MBT]]
            }}
            text {{Aircraft specs|max speed mach=3.3|length m=32.74}}
            """);
        Assert.Contains(new SpecField("weight", "M1: 60 ST, M1A2: 73.6 ST"), specs);
        Assert.Contains(new SpecField("type", "MBT"), specs);
        Assert.Contains(new SpecField("length m", "32.74"), specs);
        Assert.DoesNotContain(specs, s => s.Name == "image" || s.Value.Contains("99"));
    }

    [Fact]
    public void Infobox_ReadsRangeConversion() =>
        Assert.Equal("10-12 km", InfoboxParser.Parse("{{Infobox x|range={{convert|10|to|12|km|mi}}}}").Single().Value);

    [Fact]
    public void Chunker_KeepsSpecsWholeAndFindsVariants()
    {
        var specs = Enumerable.Range(0, 100).Select(i => new SpecField($"field {i}", new string('x', 30))).ToArray();
        var body = new string('a', 60);
        var chunks = Chunker.Split(Article(
            $"{body}\n== Design ==\n{body}\n== Variants and upgrades ==\n=== M1A1 ===\n{body}\n==== HA ====\n{body}", specs));
        Assert.True(chunks[0].Text.Length > Chunker.MaxChars);
        Assert.Equal("unknown", chunks.Single(c => c.Section == "Design").Variant);
        Assert.Equal(2, chunks.Count(c => c.Variant == "M1A1"));
        Assert.Equal(chunks.Count, chunks.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void Chunker_ExcludesAppendicesAndOutOfScope()
    {
        var body = new string('a', 60);
        var chunks = Chunker.Split(Article(
            $"== References ==\n{body}\n== History ==\n=== Russo-Ukrainian War ===\n==== Detail ====\n{body}\n== Design ==\n{body}"));
        Assert.Equal("Design", Assert.Single(chunks).Section);
    }

    [Fact]
    public void Chunker_SplitsOnSentences()
    {
        var text = string.Join(' ', Enumerable.Repeat("This is a whole sentence about a tank.", 100));
        var parts = Chunker.Parts(text).ToList();
        Assert.True(parts.Count > 1);
        Assert.All(parts, p => Assert.True(p.Length <= Chunker.MaxChars && p.EndsWith('.')));
    }

    [Fact]
    public void Index_RanksFiltersAndReusesVectors()
    {
        var chunks = new[]
        {
            new Chunk("1", "M1 Abrams", "unknown", "Design", "turbine engine", "u", 1),
            new Chunk("2", "M1 Abrams", "M1A2", "Variants > M1A2", "armor armor", "u", 1),
            new Chunk("3", "T-34", "unknown", "Design", "diesel engine", "u", 1)
        };
        var path = Path.Combine(_folder, "index.db");
        var embedder = new WordEmbedder();
        var index = new VectorIndex(path, embedder);
        Assert.Equal(3, index.Build(chunks));
        Assert.Equal("2", index.Search("armor", 1)[0].Chunk.Id);
        Assert.Equal("3", Assert.Single(index.Search("engine", 5, equipment: "t-34")).Chunk.Id);
        Assert.Equal("2", Assert.Single(index.Search("engine", 5, variant: "M1A2")).Chunk.Id);
        Assert.Equal(0, new VectorIndex(path, embedder).Build(chunks));
    }

    [Fact]
    public void VariantFilter_MatchesWholeTermsOnly()
    {
        var index = new VectorIndex(Path.Combine(_folder, "v.db"), new WordEmbedder());
        index.Build([
            new Chunk("1", "M1 Abrams", "unknown", "Specs", "mass: M1: 60 t, M1A2: 73 t engine", "u", 1),
            new Chunk("2", "M1 Abrams", "M1A2", "Variants > M1A2", "engine", "u", 1)]);
        Assert.Equal("1", Assert.Single(index.Search("engine", 5, variant: "M1")).Chunk.Id);
        Assert.Equal(2, index.Search("engine", 5, variant: "m1a2").Count);
    }

    private FactSearch Search(float minScore, params Chunk[] chunks)
    {
        var index = new VectorIndex(Path.Combine(_folder, "f.db"), new WordEmbedder());
        index.Build(chunks);
        Article[] articles =
        [
            Article("") with { Aliases = ["Abrams"] },
            Article("") with { Title = "Lockheed F-117 Nighthawk" },
            Article("") with { Title = "Tiger I" },
            Article("") with { Title = "Tiger II" },
            Article("") with { Title = "T-34" },
            Article("") with { Title = "M109 howitzer" },
            Article("") with { Title = "Schwerer Gustav" }
        ];
        return new FactSearch(index, articles, minScore);
    }

    [Theory]
    [InlineData("m1 abrams", "M1 Abrams")]
    [InlineData("Abrams", "M1 Abrams")]
    [InlineData("F-117", "Lockheed F-117 Nighthawk")]
    [InlineData("Tiger I", "Tiger I")]
    [InlineData("Tiger", null)]
    [InlineData("Death Star", null)]
    [InlineData("T-34-85", "T-34")]
    [InlineData("M109A6", "M109 howitzer")]
    [InlineData("Gustav gun", "Schwerer Gustav")]
    // „M1” e prea scurt: în corpus există și M1 Garand, deci varianta nu se ghicește.
    [InlineData("M1A2", null)]
    [InlineData("big gun", null)]
    public void Resolve_FindsUniqueEquipment(string name, string? expected) => Assert.Equal(expected, Search(0).Resolve(name));

    [Fact]
    public void Search_RelaxesVariantOnceWhenNothingMatches()
    {
        var result = Search(0.5f, new Chunk("1", "M1 Abrams", "unknown", "Design", "engine", "u", 1))
            .Search("engine", 5, "M1 Abrams", "M9");
        Assert.True(result.Reformulated);
        Assert.Equal("1", Assert.Single(result.Hits).Chunk.Id);
    }

    [Fact]
    public void SearchTool_ReturnsCitationsAndStructuredErrors()
    {
        var tool = new SearchFactsTool(Search(0, new Chunk("c1", "M1 Abrams", "unknown", "Design", "engine", "url", 7)), new TaskContext(20));
        var hit = Assert.Single(tool.Search("engine", "Abrams").Data!.Hits);
        Assert.Equal(("c1", "url", 7L), (hit.ChunkId, hit.Url, hit.RevisionId));
        Assert.Equal("unknown_equipment", tool.Search("engine", "Death Star").ErrorCode);
        Assert.Equal("invalid_query", tool.Search(" ").ErrorCode);
        Assert.Equal("invalid_top_k", tool.Search("x", topK: 9).ErrorCode);
        Assert.Equal("no_results", tool.Search("engine", "Tiger I").ErrorCode);
    }

    [Fact]
    public void MissingEquipment_StaysUntilNamedEquipmentIsFound()
    {
        var context = new TaskContext(20);
        var tool = new SearchFactsTool(Search(0, new Chunk("c1", "M1 Abrams", "unknown", "Design", "engine", "url", 7)), context);
        tool.Search("engine", "Challenger 2");
        tool.Search("engine");
        Assert.Contains("Challenger 2", context.Blocking()!.Value.Step.Message);
        tool.Search("engine", "Abrams");
        Assert.Null(context.Blocking());
    }

    [Fact]
    public void MissingEquipment_ClearedWhenGeneralSearchFindsTheName()
    {
        var context = new TaskContext(20);
        var tool = new SearchFactsTool(Search(0, new Chunk("c1", "M1 Abrams", "unknown", "Design", "The XM1 engine prototype", "url", 7)), context);
        tool.Search("engine", "XM1");
        Assert.NotNull(context.Blocking());
        tool.Search("engine");
        Assert.Null(context.Blocking());
    }

    [Theory]
    [InlineData("63 short tons", "The M1A1 weighed 63 short tons [abc].", true)]
    [InlineData("4,520 mph (Mach 6.7)", "It reached 4520 miles per hour, Mach 6.7.", true)]
    [InlineData("4,520 mph (Mach 6.7)", "It reached 4,520 miles per hour.", false)]
    [InlineData("188 t", "It weighed 189 tonnes.", false)]
    [InlineData("a rotating radar dome (rotodome)", "It carries a rotodome, a rotating radar dome.", true)]
    [InlineData("AN/SPY-1", "The AN/SPY-1 radar is the core.", true)]
    [InlineData("AN/SPY-1", "A phased array radar.", false)]
    [InlineData("8", "The B-52 has eight engines.", true)]
    [InlineData("2", "Two XB-70s were built.", true)]
    [InlineData("8", "Someone built it.", false)]
    public void AnswerCheck_ScoresKeyContent(string expected, string reply, bool ok) =>
        Assert.Equal(ok, AnswerCheck.IsCorrect(expected, reply));

    [Fact]
    public void AnswerCheck_CitationMustComeFromExpectedDocument()
    {
        var chunks = new Dictionary<string, Chunk> { ["0123456789ab"] = new("0123456789ab", "M1 Abrams", "unknown", "S", "t", "u", 1) };
        Assert.True(AnswerCheck.CitesDocument("63 ST [0123456789ab]", "M1 Abrams", chunks));
        Assert.False(AnswerCheck.CitesDocument("63 ST [0123456789ab]", "T-34", chunks));
        Assert.False(AnswerCheck.CitesDocument("63 ST", "M1 Abrams", chunks));
    }

    [Fact]
    public async Task Ingest_RetriesAndDoesNotDownloadTwice()
    {
        var handler = new FakeWikipedia(failures: 1);
        var ingestor = new WikipediaIngestor(new HttpClient(handler), _folder, TimeSpan.Zero);
        var sources = new[] { new CorpusSource("Tsar Tank", []) };
        Assert.Equal(1, await ingestor.RunAsync(sources, _ => { }));
        Assert.Equal(0, await ingestor.RunAsync(sources, _ => { }));
        Assert.Equal(2, handler.Calls);
        var article = Assert.Single(WikipediaIngestor.LoadArticles(_folder));
        Assert.Equal((42, "CC BY-SA 4.0"), (article.RevisionId, article.License));
    }

    [Fact]
    public async Task Ingest_StopsAfterRepeatedFailures()
    {
        var ingestor = new WikipediaIngestor(new HttpClient(new FakeWikipedia(failures: 99)), _folder, TimeSpan.Zero);
        await Assert.ThrowsAsync<HttpRequestException>(() => ingestor.RunAsync([new("X", [])], _ => { }));
        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    private sealed class WordEmbedder : IEmbedder
    {
        private static readonly string[] Words = ["engine", "armor", "turbine", "diesel"];
        public string ModelId => "test";
        public float[] EmbedPassage(string text) => EmbedQuery(text);
        public float[] EmbedQuery(string text) =>
            [.. Words.Select(w => (float)text.Split([' ', '.']).Count(t => t == w)), 0.01f];
    }

    private sealed class FakeWikipedia(int failures) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Calls++ < failures) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            const string body = """
                {"query":{"pages":[{"title":"Tsar Tank","fullurl":"https://en.wikipedia.org/wiki/Tsar_Tank","extract":"Text.",
                "revisions":[{"revid":42,"timestamp":"2026-01-01T00:00:00Z","slots":{"main":{"content":"{{Infobox weapon|weight=60 t}}"}}}]}]}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
