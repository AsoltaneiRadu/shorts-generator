using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Arsenal.Tools.Rendering;

public sealed record RenderedVideo(string Path, double Seconds, string Sha256);

public sealed class RenderException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public interface IRenderer
{
    /// <summary>Randează job.json din folder; rezultatul este verificat înainte de a fi întors.</summary>
    Task<RenderedVideo> RenderAsync(string folder, double maxSeconds, CancellationToken cancellationToken);
}

public sealed record RendererOptions(
    string Python, string Script, TimeSpan Timeout, string Ffprobe = "ffprobe");

/// <summary>Rulează rendererul Python ca proces separat, fără shell și fără secretele din mediu.</summary>
public sealed class ProcessRenderer(RendererOptions options) : IRenderer
{
    private const int InvalidJob = 2;
    private static readonly string[] AllowedEnvironment =
        ["PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE", "PATHEXT", "LANG"];

    public async Task<RenderedVideo> RenderAsync(string folder, double maxSeconds, CancellationToken cancellationToken)
    {
        var final = Path.Combine(folder, "video.mp4");
        var temporary = Path.Combine(folder, "rendering.mp4");
        try
        {
            var run = await RunAsync(options.Python,
                ["-I", "-B", options.Script, "--input", Path.Combine(folder, "job.json"), "--output", temporary],
                options.Timeout, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, "render.log"), run.Error, cancellationToken);
            if (run.ExitCode == InvalidJob) throw new RenderException("invalid_job", InvalidReason(run.Error));
            if (run.ExitCode != 0) throw new RenderException("render_failed", "Randarea a eșuat; detalii în render.log.");

            var seconds = await ProbeAsync(temporary, maxSeconds, cancellationToken);
            string hash;
            await using (var stream = File.OpenRead(temporary))
                hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            File.Move(temporary, final, overwrite: true);
            return new RenderedVideo(final, seconds, hash);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Aplică regulile rendererului fără să randeze.</summary>
    public async Task CheckAsync(string folder, CancellationToken cancellationToken)
    {
        var run = await RunAsync(options.Python, ["-I", "-B", options.Script, "--check", "--input", Path.Combine(folder, "job.json")],
            TimeSpan.FromMinutes(1), cancellationToken);
        if (run.ExitCode == InvalidJob) throw new RenderException("invalid_job", InvalidReason(run.Error));
        if (run.ExitCode != 0) throw new RenderException("render_failed", "Verificarea jobului a eșuat.");
    }

    private async Task<double> ProbeAsync(string path, double maxSeconds, CancellationToken cancellationToken)
    {
        var run = await RunAsync(options.Ffprobe,
            ["-v", "error", "-show_entries", "stream=codec_type,width,height:format=duration", "-of", "json", path],
            TimeSpan.FromSeconds(30), cancellationToken);
        if (run.ExitCode != 0) throw new RenderException("invalid_video", "Fișierul rezultat nu este un video valid.");
        return CheckProbe(run.Output, maxSeconds);
    }

    internal static double CheckProbe(string json, double maxSeconds)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var video = root.TryGetProperty("streams", out var streams)
            && streams.EnumerateArray().Any(s => s.GetProperty("codec_type").GetString() == "video"
                && s.GetProperty("width").GetInt32() == 1080 && s.GetProperty("height").GetInt32() == 1920);
        if (!video) throw new RenderException("invalid_video", "Video-ul nu are 1080x1920.");
        if (!root.TryGetProperty("format", out var format) || !format.TryGetProperty("duration", out var duration)
            || !double.TryParse(duration.GetString(), CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
            throw new RenderException("invalid_video", "Video-ul nu are durată.");
        if (seconds > maxSeconds + 0.5)
            throw new RenderException("too_long", $"Video-ul are {seconds:F1} s, peste limita de {maxSeconds:F0} s.");
        return seconds;
    }

    private sealed record RunResult(int ExitCode, string Output, string Error);

    private static async Task<RunResult> RunAsync(
        string program, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        var kept = AllowedEnvironment.Select(n => (Name: n, Value: Environment.GetEnvironmentVariable(n)))
            .Where(v => v.Value is not null).ToList();
        start.Environment.Clear();
        foreach (var (name, value) in kept) start.Environment[name] = value;

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new RenderException("renderer_missing", "Procesul nu a pornit.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new RenderException("renderer_missing", $"Lipsește programul {Path.GetFileName(program)} (vezi README).");
        }
        using (process)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(limit.Token);
                var error = process.StandardError.ReadToEndAsync(limit.Token);
                await Task.WhenAll(output, error);
                await process.WaitForExitAsync(limit.Token);
                return new RunResult(process.ExitCode, await output, await error);
            }
            catch (OperationCanceledException)
            {
                // Oprește și FFmpeg-ul pornit de Python, apoi așteaptă eliberarea fișierelor.
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                cancellationToken.ThrowIfCancellationRequested();
                throw new RenderException("timeout", $"Randarea a depășit {timeout.TotalSeconds:F0} s.");
            }
        }
    }

    // Doar mesajul validatorului ajunge la model; restul rămâne în render.log.
    private static string InvalidReason(string error) =>
        error.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("invalid: "))?["invalid: ".Length..]
            ?? "Job invalid.";
}
