using System.Text.Json;

namespace Arsenal.Tools.Publishing;

/// <summary>Ce s-a randat și din ce surse. Scris de cod la randare, citit la aprobare și upload.</summary>
public sealed record RenderRecord(
    string RenderId, string Equipment, string VideoPath, double Seconds, string Sha256,
    IReadOnlyList<string> MediaIds, IReadOnlyList<string> ChunkIds, IReadOnlyList<string> Steps)
{
    private const string FileName = "render.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public void Save(string folder) => File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(this, Json));

    /// <summary>Doar id-uri generate de noi: un id ales de model nu poate ieși din folderul de lucru.</summary>
    public static RenderRecord? Load(string workFolder, string renderId)
    {
        if (renderId is not { Length: 32 } || !renderId.All(Uri.IsHexDigit)) return null;
        var path = Path.Combine(Path.GetFullPath(workFolder), renderId, FileName);
        return File.Exists(path) ? JsonSerializer.Deserialize<RenderRecord>(File.ReadAllText(path)) : null;
    }
}
