using System.Net;
using System.Text.Json;
using Arsenal.Core;
using Arsenal.Data;
using Arsenal.Rag;
using Arsenal.Tools.Media;

namespace Arsenal.Tests;

public sealed class MediaTests : IDisposable
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0];
    private readonly string _folder = Directory.CreateTempSubdirectory("arsenal-media-").FullName;
    private readonly MediaStore _store;

    public MediaTests() => _store = new MediaStore(Path.Combine(_folder, "media.db"));
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly Article[] Articles =
    [
        new("M1 Abrams", "u", 1, DateTimeOffset.UnixEpoch, "CC", ["Abrams tank"], [new("mass", "60")], ""),
        new("Lockheed SR-71 Blackbird", "u", 1, DateTimeOffset.UnixEpoch, "CC", ["SR-71 Blackbird"], [new("crew", "2")], "")
    ];

    [Theory]
    [InlineData("pd", "Public domain", "", true)]
    [InlineData("cc0", "CC0", "", true)]
    [InlineData("cc-by-2.0", "CC BY 2.0", "", true)]
    [InlineData("cc-by-3.0-us", "CC BY 3.0 us", "", true)]
    [InlineData("cc-by-sa-4.0", "CC BY-SA 4.0", "", false)]
    [InlineData("cc-by-nc-2.0", "CC BY-NC 2.0", "", false)]
    [InlineData("cc-by-nd-2.0", "CC BY-ND 2.0", "", false)]
    [InlineData("pd", "CC BY-NC 2.0", "", false)]
    [InlineData("pd", "Public domain", "trademarked", false)]
    [InlineData("attribution", "Attribution", "", false)]
    [InlineData("", "", "", false)]
    public void License_Allowlist(string code, string name, string restrictions, bool allowed) =>
        Assert.Equal(allowed, MediaRules.LicenseAllowed(code, name, restrictions));

    [Theory]
    [InlineData("SR 71 at Beale", true)]
    [InlineData("SR71 takeoff", true)]
    [InlineData("M1 Abrams tank on range", true)]
    [InlineData("M1 Garand rifle", false)]
    [InlineData("XSR-710 engine", false)]
    public void Relevance_UsesWholeTerms(string text, bool expected) =>
        Assert.Equal(expected, MediaRules.Relevant(["M1 Abrams", "SR-71 Blackbird"], text));

    [Fact]
    public void Clean_RemovesHiddenAndEncodedText() =>
        Assert.Equal("A & B", MediaRules.Clean("<b>A</b> &amp; B<span style=\"display: none;\">Unknown author</span>"));

    private static object Page(int id, string title, string code = "pd", string license = "Public domain", string author = "US Army",
        string url = "https://upload.wikimedia.org/a.jpg", int width = 2000, string description = "Training") => new
        {
            pageid = id,
            index = id,
            title = "File:" + title,
            imageinfo = new[]
            {
                new
                {
                    width, height = 1500, mime = "image/jpeg", url, thumburl = url,
                    descriptionurl = "https://commons.wikimedia.org/wiki/File:" + id,
                    extmetadata = new Dictionary<string, object>
                    {
                        ["License"] = new { value = code }, ["LicenseShortName"] = new { value = license },
                        ["Artist"] = new { value = author }, ["ImageDescription"] = new { value = description }
                    }
                }
            }
        };

    private (SearchMediaTool Tool, FakeWeb Web) Tool(params object[] pages)
    {
        var web = new FakeWeb();
        web.Search = JsonSerializer.Serialize(new { query = new { pages } });
        var index = new VectorIndex(Path.Combine(_folder, "i.db"), new NoEmbedder());
        return (new SearchMediaTool(new SafeHttp(web, TimeSpan.Zero), _store, new FactSearch(index, Articles, 0), Articles,
            Path.Combine(_folder, "media")), web);
    }

    [Fact]
    public async Task Search_AcceptsOnlyFreeRelevantSafeMedia()
    {
        var (tool, _) = Tool(
            Page(1, "M1 Abrams a.jpg"), Page(2, "M1 Abrams b.jpg"), Page(3, "M1 Abrams c.jpg"),
            Page(4, "M1 Abrams sa.jpg", "cc-by-sa-4.0", "CC BY-SA 4.0"), Page(5, "M1 Abrams odd.jpg", "", ""),
            Page(6, "Leopard 2.jpg"), Page(7, "M1 Abrams small.jpg", width: 500),
            Page(8, "M1 Abrams wreck.jpg"), Page(10, "M1 Abrams special armor.jpg"),
            Page(11, "M1 Abrams sheet.jpg", description: "SECRET"), Page(9, "M1 Abrams by.jpg", "cc-by-2.0", "CC BY 2.0", author: ""));
        var result = await tool.SearchAsync("M1 Abrams");
        Assert.Equal(["commons-1", "commons-2", "commons-3"], result.Data!.Select(m => m.MediaId));
        Assert.NotNull(tool.Find("commons-1"));
        Assert.Null(tool.Find("commons-4"));
        Assert.Null(tool.Find("../secret"));
    }

    [Fact]
    public async Task Search_ReportsInsufficientMediaWithCount()
    {
        var (tool, _) = Tool(Page(1, "M1 Abrams a.jpg"), Page(2, "M1 Abrams b.jpg"));
        var result = await tool.SearchAsync("M1 Abrams");
        Assert.Equal("insufficient_media", result.ErrorCode);
        Assert.Contains("2", result.Message);
    }

    [Fact]
    public async Task Search_UsesCacheAndKeepsEarlierFiles()
    {
        var (tool, web) = Tool(Page(1, "M1 Abrams a.jpg"), Page(2, "M1 Abrams b.jpg"), Page(3, "M1 Abrams c.jpg"));
        await tool.SearchAsync("M1 Abrams");
        var calls = web.Calls;
        Assert.Equal(3, (await tool.SearchAsync("M1 Abrams")).Data!.Count);
        Assert.Equal(calls, web.Calls);
    }

    [Fact]
    public async Task Search_SkipsFakeImagesAndForbiddenHosts()
    {
        var (tool, web) = Tool(Page(1, "M1 Abrams a.jpg", url: "https://evil.test/a.jpg"),
            Page(2, "M1 Abrams b.jpg", url: "https://upload.wikimedia.org/html.jpg"),
            Page(3, "M1 Abrams c.jpg", url: "https://upload.wikimedia.org/redirect.jpg"));
        Assert.Equal("insufficient_media", (await tool.SearchAsync("M1 Abrams")).ErrorCode);
        Assert.DoesNotContain("evil.test", web.Hosts);
        Assert.Empty(_store.ForEquipment("M1 Abrams"));
    }

    [Fact]
    public async Task Search_SanitizesModelWords()
    {
        var (tool, web) = Tool();
        await tool.SearchAsync("M1 Abrams", "museum\" OR insource:/x/");
        Assert.DoesNotContain("insource%3A", web.LastUrl);
    }

    [Fact]
    public async Task Search_RejectsUnknownEquipment() =>
        Assert.Equal("unknown_equipment", (await Tool().Tool.SearchAsync("Death Star")).ErrorCode);

    [Theory]
    [InlineData("http://upload.wikimedia.org/a")]
    [InlineData("https://upload.wikimedia.org.evil.test/a")]
    [InlineData("https://upload.wikimedia.org:8443/a")]
    [InlineData("https://user@evil.test/a")]
    [InlineData("file:///c:/secret")]
    [InlineData("https://127.0.0.1/a")]
    public async Task Http_RejectsForbiddenAddresses(string url)
    {
        var web = new FakeWeb();
        var error = await Assert.ThrowsAsync<SourceException>(() => new SafeHttp(web).GetAsync(url, 100, default));
        Assert.Equal("forbidden_host", error.Code);
        Assert.Equal(0, web.Calls);
    }

    [Fact]
    public async Task Http_RetriesBusySourceThenSucceeds()
    {
        var web = new FakeWeb { Busy = 2 };
        Assert.Equal(Jpeg, await new SafeHttp(web, TimeSpan.Zero).GetAsync("https://upload.wikimedia.org/a.jpg", 100, default));
        Assert.Equal(3, web.Calls);
    }

    [Fact]
    public async Task Http_GivesUpOnLongRetryAfter()
    {
        var web = new FakeWeb { Busy = 9, RetryAfter = TimeSpan.FromMinutes(10) };
        var error = await Assert.ThrowsAsync<SourceException>(
            () => new SafeHttp(web, TimeSpan.Zero).GetAsync("https://upload.wikimedia.org/a.jpg", 100, default));
        Assert.Equal(("source_busy", 1), (error.Code, web.Calls));
    }

    [Fact]
    public async Task Http_ReportsTimeoutAndSize()
    {
        var slow = await Assert.ThrowsAsync<SourceException>(() =>
            new SafeHttp(new FakeWeb { TimesOut = true }, TimeSpan.Zero).GetAsync("https://upload.wikimedia.org/a.jpg", 100, default));
        Assert.Equal("timeout", slow.Code);
        var large = await Assert.ThrowsAsync<SourceException>(() =>
            new SafeHttp(new FakeWeb(), TimeSpan.Zero).GetAsync("https://upload.wikimedia.org/a.jpg", 3, default));
        Assert.Equal("too_large", large.Code);
    }

    private CandidatesTool Candidates(string events, params string[] used) =>
        new(new SafeHttp(new FakeWeb { Events = events }, TimeSpan.Zero), _store, Articles, () => used, () => new DateOnly(2026, 11, 24));

    private const string Events = """
        {"events":[
          {"year":1964,"text":"The Lockheed SR-71 flies for the first time.","pages":[{"titles":{"normalized":"Lockheed SR-71 Blackbird"}}]},
          {"year":1990,"text":"An M1 Abrams crew is killed.","pages":[]},
          {"year":2000,"text":"A treaty is signed.","pages":[]}]}
        """;

    [Fact]
    public async Task Candidates_MatchCorpusAndSkipSensitiveEvents()
    {
        var result = (await Candidates(Events).GetAsync()).Data!;
        var match = Assert.Single(result.Anniversaries);
        Assert.Equal(("Lockheed SR-71 Blackbird", 1964, "linked article"), (match.Equipment, match.Year, match.MatchedBy));
        Assert.Equal(2, result.UnusedTopics.Count);
    }

    [Fact]
    public async Task Candidates_ExcludePublishedAndAllowEmpty()
    {
        var result = (await Candidates(Events, "SR-71 Blackbird").GetAsync()).Data!;
        Assert.Empty(result.Anniversaries);
        Assert.Equal(["M1 Abrams"], result.UnusedTopics);
    }

    [Theory]
    [InlineData(null, 8, "invalid_days")]
    [InlineData("24.11.2026", 1, "invalid_date")]
    public async Task Candidates_ValidateArguments(string? date, int days, string code) =>
        Assert.Equal(code, (await Candidates(Events).GetAsync(date, days)).ErrorCode);

    [Fact]
    public void Attribution_ComesFromMetadata()
    {
        var text = SearchMediaTool.Attribution([new MediaRecord("1", "M1", "Tank.jpg", "Ann", "CC BY 2.0", "https://l", "https://p", "", "image")]);
        Assert.Equal("\"Tank.jpg\" by Ann, CC BY 2.0 (https://l), https://p (cropped, color graded)", text);
    }

    private sealed class NoEmbedder : IEmbedder
    {
        public string ModelId => "none";
        public float[] EmbedPassage(string text) => [1];
        public float[] EmbedQuery(string text) => [1];
    }

    private sealed class FakeWeb : HttpMessageHandler
    {
        public string Search { get; set; } = "{}";
        public string Events { get; init; } = "{}";
        public int Busy { get; init; }
        public TimeSpan? RetryAfter { get; init; }
        public bool TimesOut { get; init; }
        public int Calls { get; private set; }
        public string LastUrl { get; private set; } = "";
        public HashSet<string> Hosts { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUrl = request.RequestUri!.AbsoluteUri;
            Hosts.Add(request.RequestUri.Host);
            if (TimesOut) throw new TaskCanceledException();
            if (Calls <= Busy)
            {
                var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                if (RetryAfter is not null) busy.Headers.RetryAfter = new(RetryAfter.Value);
                return Task.FromResult(busy);
            }
            if (LastUrl.EndsWith("redirect.jpg"))
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("https://evil.test/a.jpg");
                return Task.FromResult(redirect);
            }
            HttpContent content = request.RequestUri.Host switch
            {
                "commons.wikimedia.org" => new StringContent(Search),
                "api.wikimedia.org" => new StringContent(Events),
                _ when LastUrl.EndsWith("html.jpg") => new StringContent("<html>"),
                _ => new ByteArrayContent(Jpeg)
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
