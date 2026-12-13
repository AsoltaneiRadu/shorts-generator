using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.Util.Store;
using Google.Apis.YouTube.v3;
using Google.Apis.YouTube.v3.Data;

namespace Arsenal.Tools.Publishing;

/// <summary>YouTube Data API v3. Prima folosire deschide browserul pentru login; token-ul rămâne în afara repo-ului.</summary>
public sealed class YouTubePublisher(string clientSecretPath, string tokenFolder) : IVideoPublisher
{
    private static readonly string[] Scopes = [YouTubeService.Scope.YoutubeUpload, YouTubeService.Scope.YoutubeReadonly];
    private const string EducationCategory = "27";
    // Implicit, clientul renunță după 100 s pe cerere; pe o conexiune lentă, o bucată de upload depășește limita.
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(10);
    private const int ChunkSize = ResumableUpload.MinimumChunkSize * 4;
    private YouTubeService? _service;

    public async Task<IReadOnlyList<string>> MyChannelsAsync(CancellationToken cancellationToken)
    {
        var request = (await ServiceAsync(cancellationToken)).Channels.List("id");
        request.Mine = true;
        var response = await request.ExecuteAsync(cancellationToken);
        return [.. (response.Items ?? []).Select(c => c.Id)];
    }

    public async Task<string> UploadPrivateAsync(string path, VideoMetadata metadata, CancellationToken cancellationToken)
    {
        var video = new Video
        {
            Snippet = new VideoSnippet { Title = metadata.Title, Description = metadata.Description, Tags = [.. metadata.Tags], CategoryId = EducationCategory },
            // Privat e fixat aici, nu primit ca argument. Fără publishAt: ora rămâne doar în calendar.
            Status = new VideoStatus { PrivacyStatus = "private", SelfDeclaredMadeForKids = false, ContainsSyntheticMedia = true }
        };
        await using var file = File.OpenRead(path);
        var upload = (await ServiceAsync(cancellationToken)).Videos.Insert(video, "snippet,status", file, "video/mp4");
        upload.ChunkSize = ChunkSize;
        var progress = await upload.UploadAsync(cancellationToken);
        if (progress.Status != UploadStatus.Completed || upload.ResponseBody?.Id is not { } id)
            throw new PublishException("upload_failed", $"Încărcarea nu s-a încheiat ({progress.Status}): {progress.Exception?.Message}");
        return id;
    }

    private async Task<YouTubeService> ServiceAsync(CancellationToken cancellationToken)
    {
        if (_service is not null) return _service;
        if (!File.Exists(clientSecretPath)) throw new PublishException("youtube_not_configured", "Lipsește fișierul OAuth client_secret (vezi README).");
        var secrets = (await GoogleClientSecrets.FromFileAsync(clientSecretPath, cancellationToken)).Secrets;
        var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(secrets, Scopes, "arsenal", cancellationToken,
            new FileDataStore(tokenFolder, fullPath: true));
        _service = new YouTubeService(new BaseClientService.Initializer { HttpClientInitializer = credential, ApplicationName = "ArsenalFiles" });
        _service.HttpClient.Timeout = RequestTimeout;
        return _service;
    }
}
