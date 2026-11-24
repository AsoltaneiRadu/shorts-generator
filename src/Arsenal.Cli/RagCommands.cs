using System.Diagnostics;
using System.Security.Cryptography;
using Arsenal.Rag;

/// <summary>Comenzi locale pentru corpus; nu folosesc modelul plătit.</summary>
internal static class RagCommands
{
    private const string Sources = "corpus/sources.json";
    private const string Articles = "corpus/articles";
    private const string Model = "data/models/bge-small-en-v1.5";
    private const string Database = "data/index.db";

    public static async Task IngestAsync()
    {
        using var http = WikipediaIngestor.CreateHttp();
        var count = await new WikipediaIngestor(http, Articles)
            .RunAsync(WikipediaIngestor.LoadSources(Sources), Console.WriteLine);
        var articles = WikipediaIngestor.LoadArticles(Articles);
        Console.WriteLine($"{count} descărcate, {articles.Count} articole, {articles.Sum(a => Chunker.Split(a).Count)} fragmente");
    }

    public static void Index()
    {
        using var embedder = new BgeEmbedder(Model);
        var watch = Stopwatch.StartNew();
        var chunks = Load();
        var computed = new VectorIndex(Database, embedder).Build(chunks, (done, total) =>
        {
            if (done % 500 == 0) Console.WriteLine($"{done}/{total} după {watch.Elapsed.TotalSeconds:F0} s");
        });
        Console.WriteLine($"{chunks.Count} fragmente, {computed} vectori calculați, {watch.Elapsed.TotalSeconds:F1} s");
    }

    public static void Search(string query)
    {
        using var embedder = new BgeEmbedder(Model);
        var index = new VectorIndex(Database, embedder);
        index.Build(Load());
        index.Search(query, 1);
        var watch = Stopwatch.StartNew();
        var hits = index.Search(query, 5);
        Console.WriteLine($"{watch.ElapsedMilliseconds} ms");
        foreach (var hit in hits)
            Console.WriteLine($"{hit.Score:F3} | {hit.Chunk.Equipment} | {hit.Chunk.Section} | "
                + hit.Chunk.Text[..Math.Min(140, hit.Chunk.Text.Length)].ReplaceLineEndings(" "));
    }

    /// <summary>recall@5 pentru varianta de bază și cea cu filtre. Setul „test” cere întrebări verificate.</summary>
    public static int Evaluate(string set, bool checkOnly)
    {
        var questions = RagEval.Load($"eval/rag-{set}.json");
        var chunks = Load();
        var broken = questions.Where(q => !chunks.Any(c => RagEval.IsRelevant(q, c))).ToList();
        Console.WriteLine($"{questions.Count} întrebări, {broken.Count} fără dovadă în corpus, "
            + $"{questions.Count(q => q.Verified)} verificate de om");
        foreach (var q in broken) Console.WriteLine($"  {q.Id}: {q.Evidence}");
        if (checkOnly || broken.Count > 0) return broken.Count;
        if (set == "test" && questions.Any(q => !q.Verified))
        {
            Console.WriteLine("Setul de test nu rulează până nu e verificat integral.");
            return 1;
        }

        using var embedder = new BgeEmbedder(Model);
        var index = new VectorIndex(Database, embedder);
        index.Build(chunks);
        var search = new FactSearch(index, WikipediaIngestor.LoadArticles(Articles), FactSearch.DefaultMinScore);
        var (plain, filtered) = (0, 0);
        foreach (var q in questions)
        {
            var basic = index.Search(q.Question, 5);
            var full = search.Search(q.Question, 5, q.Document, q.Variant);
            var (a, b) = (RagEval.Found(q, basic), RagEval.Found(q, full.Hits));
            if (a) plain++;
            if (b) filtered++;
            Console.WriteLine($"{q.Id} bază {(a ? "da" : "NU")} {basic[0].Score:F3} | filtre {(b ? "da" : "NU")} "
                + $"{(full.Hits.Count > 0 ? full.Hits[0].Score : 0):F3}{(full.Reformulated ? " reformulat" : "")} | {q.Question}");
        }
        Console.WriteLine($"recall@5 bază {(double)plain / questions.Count:F2}, filtre {(double)filtered / questions.Count:F2}");
        if (set == "dev")
            foreach (var q in System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText("eval/rag-outside.json"))!)
                Console.WriteLine($"în afară {index.Search(q, 1)[0].Score:F3} | {q}");
        return 0;
    }

    public static (BgeEmbedder Embedder, FactSearch Search) Open()
    {
        var embedder = new BgeEmbedder(Model);
        var index = new VectorIndex(Database, embedder);
        index.Build(Load());
        return (embedder, new FactSearch(index, WikipediaIngestor.LoadArticles(Articles), FactSearch.DefaultMinScore));
    }

    /// <summary>Descarcă modelul de la o versiune fixă și îi verifică hash-ul.</summary>
    public static async Task DownloadModelAsync()
    {
        const string source = "https://huggingface.co/BAAI/bge-small-en-v1.5/resolve/5c38ec7c405ec4b44b94cc5a9bb96e735b38267a/";
        (string Url, string File, string Hash)[] files =
        [
            ("onnx/model.onnx", "model.onnx", "828e1496d7fabb79cfa4dcd84fa38625c0d3d21da474a00f08db0f559940cf35"),
            ("vocab.txt", "vocab.txt", "07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3")
        ];
        Directory.CreateDirectory(Model);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        foreach (var (url, file, hash) in files)
        {
            var path = Path.Combine(Model, file);
            if (!File.Exists(path))
            {
                var temporary = path + ".tmp";
                await using (var input = await http.GetStreamAsync(source + url))
                await using (var output = File.Create(temporary))
                    await input.CopyToAsync(output);
                await using (var check = File.OpenRead(temporary))
                    if (Convert.ToHexStringLower(await SHA256.HashDataAsync(check)) != hash)
                        throw new InvalidDataException($"Hash greșit pentru {file}.");
                File.Move(temporary, path);
            }
            else
            {
                await using var check = File.OpenRead(path);
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(check)) != hash)
                    throw new InvalidDataException($"Hash greșit pentru {file}.");
            }
            Console.WriteLine($"{file}: ok");
        }
    }

    private static List<Chunk> Load() => [.. WikipediaIngestor.LoadArticles(Articles).SelectMany(Chunker.Split)];
}
