using System.Diagnostics;
using Arsenal.Tools.Rendering;

/// <summary>Randează un folder care conține job.json; local, fără cost API.</summary>
internal static class RenderCommand
{
    public static ProcessRenderer Create()
    {
        var root = Path.GetFullPath("renderer");
        var python = OperatingSystem.IsWindows()
            ? Path.Combine(root, ".venv", "Scripts", "python.exe")
            : Path.Combine(root, ".venv", "bin", "python");
        return new ProcessRenderer(new RendererOptions(python, Path.Combine(root, "render.py"), TimeSpan.FromMinutes(10)));
    }

    public static async Task<int> RunAsync(string folder)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var video = await Create().RenderAsync(Path.GetFullPath(folder), 45, CancellationToken.None);
            Console.WriteLine($"{video.Seconds:F1} s de video în {watch.Elapsed.TotalSeconds:F0} s, SHA-256 {video.Sha256}");
            return 0;
        }
        catch (RenderException e)
        {
            Console.Error.WriteLine($"{e.Code}: {e.Message}");
            return 1;
        }
    }
}
