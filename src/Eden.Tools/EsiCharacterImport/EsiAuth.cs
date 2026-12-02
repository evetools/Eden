using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Eden.Tools.EsiCharacterImport;

public sealed class EsiAuth
{
    private const string SsoAuthorizeUrl = "https://login.eveonline.com/v2/oauth/authorize";
    private const string SsoTokenUrl = "https://login.eveonline.com/v2/oauth/token";
    private const string DefaultScope =
        "esi-characters.read_assets.v1 esi-characters.read_bookmarks.v1 " +
        "esi-characters.read_contacts.v1 esi-characters.read_fittings.v1 " +
        "esi-characters.read_skills.v1 esi-characters.read_skillqueue.v1 " +
        "esi-industry.read_character_jobs.v1 esi-contracts.read_character_contracts.v1 " +
        "esi-killmails.read_character_killmails.v1 esi-location.read_online.v1 " +
        "esi-location.read_ship_type.v1 esi-characters.read_loyalty.v1 " +
        "esi-characters.read_notifications.v1 esi-mail.read_character_mail.v1 " +
        "esi-universe.read_structures.v1 esi-wallet.read_character_wallet.v1";

    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly string _redirectUri;
    private readonly string _scope;

    public EsiAuth(string clientId, string clientSecret, string? redirectUri = null, string? scope = null)
    {
        _clientId = clientId;
        _clientSecret = clientSecret;
        _redirectUri = redirectUri ?? "http://127.0.0.1:26004/esi/callback";
        _scope = scope ?? DefaultScope;
    }

    public string GenerateAuthorizationUrl(out string state, out string codeVerifier)
    {
        state = CreateRandomString(32);
        codeVerifier = CreateRandomString(128);
        string codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["redirect_uri"] = _redirectUri,
            ["client_id"] = _clientId,
            ["scope"] = _scope,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
        };
        string queryString = string.Join("&", query.Select(kvp => $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));
        return $"{SsoAuthorizeUrl}?{queryString}";
    }

    public async Task<EsiTokenResponse> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken = default)
    {
        using var client = new HttpClient();
        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = _clientId,
            ["client_secret"] = _clientSecret,
            ["redirect_uri"] = _redirectUri,
            ["code_verifier"] = codeVerifier,
        });
        HttpResponseMessage response = await client.PostAsync(SsoTokenUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonSerializer.Deserialize<EsiTokenResponse>(json) ?? throw new InvalidDataException("Empty token response from SSO.");
    }

    public async Task<EsiTokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        using var client = new HttpClient();
        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = _clientId,
            ["client_secret"] = _clientSecret,
        });
        HttpResponseMessage response = await client.PostAsync(SsoTokenUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonSerializer.Deserialize<EsiTokenResponse>(json) ?? throw new InvalidDataException("Empty token response from SSO.");
    }

    public HttpListener StartCallbackListener()
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"{_redirectUri.TrimEnd('/')}/");
        listener.Start();
        return listener;
    }

    public string? TryGetAuthorizationCode(HttpListenerContext context) =>
        context.Request.QueryString["code"];

    public string? TryGetAuthorizationError(HttpListenerContext context) =>
        context.Request.QueryString["error"];

    private static string CreateRandomString(int length)
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";
        byte[] data = RandomNumberGenerator.GetBytes(length);
        var sb = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            sb.Append(chars[data[i] % chars.Length]);
        }
        return sb.ToString();
    }

    private static string Base64UrlEncode(byte[] input) =>
        Convert.ToBase64String(input)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}

public sealed record EsiTokenResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string RefreshToken,
    DateTimeOffset IssuedAt = default
)
{
    public bool IsExpired(TimeSpan? clockSkew = null) =>
        IssuedAt == default || IssuedAt.AddSeconds(ExpiresIn - (clockSkew?.TotalSeconds ?? 30)) <= DateTimeOffset.UtcNow;
}
