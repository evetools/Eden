using System.Net;
using System.Text.Json;

namespace Eden.Tools.EsiCharacterImport;

public sealed class EsiClient : IDisposable
{
    private const string BaseUrl = "https://esi.evetech.net/latest";
    private readonly HttpClient _httpClient;
    private readonly string _userAgent;
    private readonly Dictionary<string, string> _etags = new();
    private int _remainingRequests = int.MaxValue;
    private DateTimeOffset _resetTime = DateTimeOffset.UtcNow;

    public EsiClient(string userAgent, TimeSpan? timeout = null)
    {
        _userAgent = userAgent ?? "EdenEsiCharacterImport/1.0";
        _httpClient = new HttpClient
        {
            Timeout = timeout ?? TimeSpan.FromMinutes(5),
            BaseAddress = new Uri(BaseUrl),
        };
        _httpClient.DefaultRequestHeaders.Add("User-Agent", _userAgent);
        _httpClient.DefaultRequestHeaders.Add("Accept", "application/json");
    }

    public async Task<T?> GetAsync<T>(string path, string? etag = null, CancellationToken cancellationToken = default)
        where T : class
    {
        await WaitForRateLimitAsync(cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (etag is not null)
        {
            request.Headers.Add("If-None-Match", etag);
        }

        HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return null;
        }

        UpdateRateLimitHeaders(response);

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new EsiUnauthorizedException($"ESI 403 Forbidden for {path}: {body}");
        }

        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.Headers.TryGetValues("ETag", out var etagValues))
        {
            string? eTag = etagValues.FirstOrDefault();
            if (eTag is not null && etag is not null)
            {
                _etags[path] = eTag;
            }
        }

        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    public async Task<T?> GetWithETag<T>(string path, CancellationToken cancellationToken = default)
        where T : class
    {
        string? etag = _etags.TryGetValue(path, out string? stored) ? stored : null;
        return await GetAsync<T>(path, etag, cancellationToken);
    }

    private async Task WaitForRateLimitAsync(CancellationToken cancellationToken)
    {
        if (_remainingRequests <= 1 && _resetTime > DateTimeOffset.UtcNow.AddSeconds(1))
        {
            TimeSpan delay = _resetTime - DateTimeOffset.UtcNow;
            await Task.Delay(delay.Add(TimeSpan.FromMilliseconds(100)), cancellationToken);
        }
    }

    private void UpdateRateLimitHeaders(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-ESI-Error-Limit-Remain", out var remainValues)
            && int.TryParse(remainValues.FirstOrDefault(), out int remain))
        {
            _remainingRequests = remain;
        }
        if (response.Headers.TryGetValues("X-ESI-Error-Limit-Reset", out var resetValues)
            && long.TryParse(resetValues.FirstOrDefault(), out long resetUnix))
        {
            _resetTime = DateTimeOffset.FromUnixTimeSeconds(resetUnix);
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

public sealed class EsiUnauthorizedException(string message) : Exception(message);
