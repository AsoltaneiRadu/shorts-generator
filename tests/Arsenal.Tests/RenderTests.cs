using System.Diagnostics;
using System.Text.Json;
using Arsenal.Core;
using Arsenal.Rag;
using Arsenal.Tools;
using Arsenal.Tools.Rendering;

namespace Arsenal.Tests;

public sealed class RenderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("arsenal-render-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly string[] Source = ["c1"];

    private static ScenarioScene Scene(string text = "A tank that never fought.", string? media = "m1", GraphicSpec? graphic = null,
        string[]? chunks = null, FactClaim[]? claims = null) => new(text, media, graphic, chunks ?? Source, claims ?? []);

    private static Scenario Scenario(params ScenarioScene[] scenes) => new("THE TANK", "THAT FAILED", scenes);

    private (RenderShortTool Tool, FakeRenderer Renderer) Tool(double maxSeconds = 45, RenderException? error = null)
    {
        var image = Path.Combine(_folder, "source.jpg");
        File.WriteAllText(image, "fake");
        var renderer = new FakeRenderer(error);
        var chunk = new Chunk("c1", "Maus", "unknown", "Specs", "weight: 188 t\ncrew: 6", "u", 1);
        var guard = new FactGuard(new Dictionary<string, Chunk> { ["c1"] = chunk }, [], _ => null);
        var context = new TaskContext(20);
        context.Retrieved(["c1"]);
        return (new RenderShortTool(renderer, new Catalog(image), Path.Combine(_folder, "work"), () => maxSeconds, "Credit", guard, context), renderer);
    }

    [Fact]
    public async Task Render_BuildsIsolatedJob()
    {
        var (tool, renderer) = Tool();
        var stats = new GraphicSpec("stats", Title: "Numbers", Rows: [new("Mass", "188", "t"), new("Crew", "6", "")]);
        var result = await tool.RenderAsync(Scenario(Scene(), Scene(graphic: stats, claims: [new("188", "t", null, "c1"), new("6", "", null, "c1")]), Scene()), default);
        Assert.Equal(ToolStatus.Ok, result.Status);
        using var job = JsonDocument.Parse(renderer.Job!);
        var scenes = job.RootElement.GetProperty("scenes");
        Assert.Equal("media0.jpg", scenes[0].GetProperty("image").GetString());
        Assert.Equal("media1.jpg", scenes[1].GetProperty("graphic").GetProperty("image").GetString());
        Assert.Equal("188", scenes[1].GetProperty("graphic").GetProperty("rows")[0].GetProperty("value").GetString());
        Assert.False(scenes[1].GetProperty("graphic").TryGetProperty("events", out _));
        Assert.DoesNotContain(_folder.Replace("\\", "\\\\"), renderer.Job);
    }

    [Theory]
    [InlineData("../../secret.jpg")]
    [InlineData("C:\\Windows\\x.jpg")]
    [InlineData("https://example.test/x.jpg")]
    public async Task Render_RejectsAnythingButKnownMediaIds(string mediaId)
    {
        var (tool, renderer) = Tool();
        var result = await tool.RenderAsync(Scenario(Scene(), Scene(media: mediaId), Scene()), default);
        Assert.Equal("unknown_media", result.ErrorCode);
        Assert.Null(renderer.Job);
    }

    [Fact]
    public async Task Render_RejectsLongScenarioBeforeRendering()
    {
        var (tool, renderer) = Tool(maxSeconds: 30);
        var text = string.Join(' ', Enumerable.Repeat("word", 30));
        Assert.Equal("too_long", (await tool.RenderAsync(Scenario(Scene(text), Scene(text), Scene(text)), default)).ErrorCode);
        Assert.Null(renderer.Job);
    }

    [Fact]
    public async Task Render_RequiresSourcesForFigures()
    {
        var (tool, _) = Tool();
        Assert.Equal("missing_source",
            (await tool.RenderAsync(Scenario(Scene(chunks: []), Scene(chunks: []), Scene(chunks: [])), default)).ErrorCode);
        Assert.Equal("unsupported_fact",
            (await tool.RenderAsync(Scenario(Scene(), Scene("It weighed 188 tonnes."), Scene()), default)).ErrorCode);
    }

    [Fact]
    public async Task Render_RejectsLongHookBeforeRendering()
    {
        var (tool, renderer) = Tool();
        var scenario = Scenario(Scene(), Scene(), Scene()) with { HookSmall = new string('A', 31) };
        Assert.Equal("invalid_hook", (await tool.RenderAsync(scenario, default)).ErrorCode);
        Assert.Null(renderer.Job);
    }

    [Fact]
    public async Task DryRun_UsesRealValidation()
    {
        var script = Path.Combine(_folder, "check.py");
        await File.WriteAllTextAsync(script, "import sys\nprint('invalid: tip', file=sys.stderr)\nsys.exit(2 if '--check' in sys.argv else 0)");
        await File.WriteAllTextAsync(Path.Combine(_folder, "job.json"), "{}");
        var dry = new DryRunRenderer(new ProcessRenderer(new RendererOptions(Python, script, TimeSpan.FromSeconds(20))));
        var error = await Assert.ThrowsAsync<RenderException>(() => dry.RenderAsync(_folder, 45, default));
        Assert.Equal(("invalid_job", "tip"), (error.Code, error.Message));
    }

    [Fact]
    public async Task Render_ReturnsRendererErrorAsData()
    {
        var (tool, _) = Tool(error: new RenderException("timeout", "prea lent"));
        Assert.Equal("timeout", (await tool.RenderAsync(Scenario(Scene(), Scene(), Scene()), default)).ErrorCode);
    }

    [Theory]
    [InlineData("""{"streams":[{"codec_type":"video","width":1920,"height":1080}],"format":{"duration":"30"}}""", "invalid_video")]
    [InlineData("""{"streams":[{"codec_type":"audio"}],"format":{"duration":"30"}}""", "invalid_video")]
    [InlineData("""{"streams":[{"codec_type":"video","width":1080,"height":1920}],"format":{}}""", "invalid_video")]
    [InlineData("""{"streams":[{"codec_type":"video","width":1080,"height":1920}],"format":{"duration":"61"}}""", "too_long")]
    public void Probe_RejectsBadVideos(string json, string code) =>
        Assert.Equal(code, Assert.Throws<RenderException>(() => ProcessRenderer.CheckProbe(json, 45)).Code);

    // Procese reale, dar cu scripturi minuscule: nu cer pachetele de randare.
    private async Task<RenderException> RunScript(string body, double timeout = 20)
    {
        var script = Path.Combine(_folder, "fake.py");
        await File.WriteAllTextAsync(script, body);
        await File.WriteAllTextAsync(Path.Combine(_folder, "job.json"), "{}");
        var renderer = new ProcessRenderer(new RendererOptions(Python, script, TimeSpan.FromSeconds(timeout)));
        return await Assert.ThrowsAsync<RenderException>(() => renderer.RenderAsync(_folder, 45, default));
    }

    private static string Python => OperatingSystem.IsWindows() ? "python" : "python3";

    [Fact]
    public async Task Process_ReportsInvalidJob()
    {
        var error = await RunScript("import sys\nprint('invalid: motiv', file=sys.stderr)\nsys.exit(2)");
        Assert.Equal(("invalid_job", "motiv"), (error.Code, error.Message));
    }

    [Fact]
    public async Task Process_HidesCrashDetails()
    {
        var error = await RunScript("raise RuntimeError('C:/secret')");
        Assert.Equal("render_failed", error.Code);
        Assert.DoesNotContain("secret", error.Message);
        Assert.Contains("secret", await File.ReadAllTextAsync(Path.Combine(_folder, "render.log")));
    }

    [Fact]
    public async Task Process_TimeoutKillsChildProcesses()
    {
        var pid = Path.Combine(_folder, "pid.txt");
        var error = await RunScript($"""
            import subprocess, sys, time
            child = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)'])
            open(r'{pid}', 'w').write(str(child.pid))
            time.sleep(60)
            """, timeout: 4);
        Assert.Equal("timeout", error.Code);
        var id = int.Parse(await File.ReadAllTextAsync(pid));
        await Task.Delay(500);
        Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == id && p.ProcessName.Contains("python"));
    }

    [Fact]
    public async Task Process_DoesNotInheritSecrets()
    {
        Environment.SetEnvironmentVariable("ARSENAL_TEST_SECRET", "value");
        var error = await RunScript(
            "import os, sys\nprint('invalid: ' + str('ARSENAL_TEST_SECRET' in os.environ), file=sys.stderr)\nsys.exit(2)");
        Assert.Equal("False", error.Message);
    }

    [Fact]
    public async Task Process_ReportsMissingProgram()
    {
        var renderer = new ProcessRenderer(new RendererOptions("no-such-python", "x.py", TimeSpan.FromSeconds(5)));
        var error = await Assert.ThrowsAsync<RenderException>(() => renderer.RenderAsync(_folder, 45, default));
        Assert.Equal("renderer_missing", error.Code);
    }

    private sealed class Catalog(string path) : IMediaCatalog
    {
        public MediaFile? Find(string mediaId) => mediaId == "m1" ? new MediaFile("m1", path, MediaKind.Image) : null;
    }

    private sealed class FakeRenderer(RenderException? error) : IRenderer
    {
        public string? Job { get; private set; }

        public Task<RenderedVideo> RenderAsync(string folder, double maxSeconds, CancellationToken cancellationToken)
        {
            Job = File.ReadAllText(Path.Combine(folder, "job.json"));
            return error is null
                ? Task.FromResult(new RenderedVideo(Path.Combine(folder, "video.mp4"), 30, "hash"))
                : Task.FromException<RenderedVideo>(error);
        }
    }
}
