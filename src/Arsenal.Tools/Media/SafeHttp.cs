using System.Net;

namespace Arsenal.Tools.Media;

public sealed class SourceException(string code, string message, bool retryable = false) : Exception(message)
{
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
}

/// <summary>Citiri HTTPS doar de pe domenii permise, inclusiv după redirect, cu limită de mărime.</summary>
public sealed class SafeHttp(HttpMessageHandler handler, TimeSpan? pause = null)
{
    private static readonly string[] Hosts =
        ["api.wikimedia.org", "commons.wikimedia.org", "upload.wikimedia.org", "thumb.wikimedia.org"];
    private const int MaxAttempts = 3;
    private const int MaxRedirects = 3;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http = new(handler) { Timeout = TimeSpan.FromSeconds(60) };
    private readonly TimeSpan _pause = pause ?? TimeSpan.FromSeconds(2);

    // Redirecturile le urmăm noi, ca să verificăm fiecare adresă.
    public static SafeHttp Create() => new(new SocketsHttpHandler { AllowAutoRedirect = false });

    public async Task<byte[]> GetAsync(string url, int maxBytes, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await FollowAsync(url, maxBytes, cancellationToken);
            }
            catch (SourceException e) when (e.Retryable && attempt < MaxAttempts)
            {
                await Task.Delay(_pause * attempt, cancellationToken);
            }
        }
    }

    private async Task<byte[]> FollowAsync(string url, int maxBytes, CancellationToken cancellationToken)
    {
        var current = Allowed(url, null);
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd(
                "ArsenalFiles/0.1 (university project; https://github.com/AsoltaneiRadu/shorts-generator)");
            try
            {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    current = Allowed(response.Headers.Location?.OriginalString, current);
                    continue;
                }
                if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                {
                    // O pauză lungă cerută de server nu blochează agentul: renunțăm la sursă.
                    var wait = response.Headers.RetryAfter?.Delta;
                    throw new SourceException("source_busy", "Sursa e ocupată.", wait is null || wait <= LongestWait);
                }
                if (!response.IsSuccessStatusCode)
                    throw new SourceException("source_error", $"Sursa a răspuns {(int)response.StatusCode}.");
                return await ReadAsync(response, maxBytes, cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new SourceException("timeout", "Sursa nu a răspuns la timp.", retryable: true);
            }
            catch (Exception e) when (e is HttpRequestException or IOException)
            {
                throw new SourceException("source_error", "Sursa nu poate fi contactată.", retryable: true);
            }
        }
        throw new SourceException("source_error", "Prea multe redirecturi.");
    }

    private static async Task<byte[]> ReadAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new SourceException("too_large", "Fișierul depășește limita.");
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            // Mărimea declarată poate lipsi sau poate fi falsă.
            if (output.Length + read > maxBytes) throw new SourceException("too_large", "Fișierul depășește limita.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static Uri Allowed(string? url, Uri? from)
    {
        var valid = from is null
            ? Uri.TryCreate(url, UriKind.Absolute, out var target)
            : Uri.TryCreate(from, url, out target);
        if (!valid || target!.Scheme != Uri.UriSchemeHttps || !target.IsDefaultPort || !Hosts.Contains(target.Host))
            throw new SourceException("forbidden_host", "Adresă în afara domeniilor permise.");
        return target;
    }
}
