using System.Security.Cryptography;
using System.Text.Json;

namespace Arsenal.Tools.Rendering;

/// <summary>Validează jobul cu regulile reale, dar nu produce video: întoarce durata estimată și hash-ul jobului. Pentru --dry-run.</summary>
public sealed class DryRunRenderer(ProcessRenderer real) : IRenderer
{
    public async Task<RenderedVideo> RenderAsync(string folder, double maxSeconds, CancellationToken cancellationToken)
    {
        await real.CheckAsync(folder, cancellationToken);
        var job = await File.ReadAllBytesAsync(Path.Combine(folder, "job.json"), cancellationToken);
        using var document = JsonDocument.Parse(job);
        var words = document.RootElement.GetProperty("scenes").EnumerateArray()
            .Sum(s => s.GetProperty("text").GetString()!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
        return new RenderedVideo(Path.Combine(folder, "video.mp4"), words / 2.2 + 0.9, Convert.ToHexStringLower(SHA256.HashData(job)));
    }
}
