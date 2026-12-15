using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpazaSure.NotificationService.Services;

/// <summary>
/// Sends phone notifications to Huawei phones without Google services through Huawei Push Kit.
/// Needs the AppGallery Connect app's id and secret at Huawei:AppId and Huawei:ClientSecret
/// (AppGallery Connect → Project settings → App information); without them Huawei push is off.
/// </summary>
public class HuaweiPushSender
{
    private const string TokenUrl = "https://oauth-login.cloud.huawei.com/oauth2/v3/token";
    private const string Success = "80000000";
    private const string PartialSuccess = "80100000";
    private const string AllTokensInvalid = "80300007";
    private const string AccessTokenExpired = "80200003";

    private readonly HttpClient _http;
    private readonly ILogger<HuaweiPushSender> _logger;
    private readonly string? _appId;
    private readonly string? _clientId;
    private readonly string? _clientSecret;

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTime _accessTokenExpires;

    public HuaweiPushSender(HttpClient http, IConfiguration config, ILogger<HuaweiPushSender> logger)
    {
        _http = http;
        _logger = logger;
        _appId = config["Huawei:AppId"];
        // App-level credentials use the app id as the OAuth client id
        _clientId = config["Huawei:ClientId"] is { Length: > 0 } id ? id : _appId;
        _clientSecret = config["Huawei:ClientSecret"];
        if (Enabled)
            _logger.LogInformation("Huawei push is on (AppGallery app {AppId}).", _appId);
        else
            _logger.LogInformation("Huawei push is off: Huawei:AppId and Huawei:ClientSecret are not set.");
    }

    public virtual bool Enabled =>
        !string.IsNullOrWhiteSpace(_appId) && !string.IsNullOrWhiteSpace(_clientSecret);

    /// <summary>Huawei's answer: how many phones it reached, and tokens it says are gone.</summary>
    public sealed record Result(int Delivered, IReadOnlyList<string> DeadTokens);

    public virtual async Task<Result> SendAsync(IReadOnlyList<string> tokens, string title, string body,
        IReadOnlyDictionary<string, string> data, string channelId, CancellationToken ct = default)
    {
        if (!Enabled || tokens.Count == 0) return new Result(0, []);

        var payload = JsonSerializer.Serialize(new
        {
            validate_only = false,
            message = new
            {
                // Handed to the app as extras on the launch intent when the person taps the push
                data = JsonSerializer.Serialize(data),
                android = new
                {
                    urgency = "HIGH",
                    notification = new
                    {
                        title,
                        body,
                        channel_id = channelId,
                        color = "#25449A",
                        default_sound = true,
                        // Service and account messages; needs self-classification rights in
                        // AppGallery Connect, otherwise Huawei decides the importance itself
                        importance = "NORMAL",
                        foreground_show = true,
                        click_action = new { type = 3 }, // open the app
                    },
                },
                token = tokens,
            },
        });

        var response = await PostMessageAsync(payload, ct);
        if (response?.Code == AccessTokenExpired)
        {
            _accessToken = null;
            response = await PostMessageAsync(payload, ct);
        }
        if (response is null) return new Result(0, []);

        switch (response.Code)
        {
            case Success:
                return new Result(tokens.Count, []);
            case PartialSuccess:
                var partial = ParsePartial(response.Msg);
                _logger.LogWarning("Huawei push: {Failed} of {Total} failed.", partial.Failure, tokens.Count);
                return new Result(partial.Success, partial.IllegalTokens ?? []);
            case AllTokensInvalid:
                return new Result(0, tokens);
            default:
                _logger.LogWarning("Huawei push failed: {Code} {Message}", response.Code, response.Msg);
                return new Result(0, []);
        }
    }

    private async Task<PushResponse?> PostMessageAsync(string payload, CancellationToken ct)
    {
        var accessToken = await GetAccessTokenAsync(ct);
        if (accessToken is null) return null;

        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://push-api.cloud.huawei.com/v1/{_appId}/messages:send")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        try
        {
            var parsed = JsonSerializer.Deserialize<PushResponse>(text);
            if (parsed?.Code is not null) return parsed;
        }
        catch (JsonException) { }
        _logger.LogWarning("Huawei push failed: HTTP {Status} {Body}", (int)response.StatusCode, text);
        return null;
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken ct)
    {
        if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpires) return _accessToken;
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpires) return _accessToken;

            using var response = await _http.PostAsync(TokenUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = _clientId!,
                ["client_secret"] = _clientSecret!,
            }), ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            OAuthResponse? token = null;
            if (response.StatusCode == HttpStatusCode.OK)
            {
                try { token = JsonSerializer.Deserialize<OAuthResponse>(text); }
                catch (JsonException) { }
            }
            if (token?.AccessToken is not { Length: > 0 })
            {
                _logger.LogError("Huawei push: could not sign in to Huawei (HTTP {Status}): {Body}",
                    (int)response.StatusCode, text);
                return null;
            }

            _accessToken = token.AccessToken;
            // Renew a few minutes early so a send never uses a token that just expired
            _accessTokenExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, token.ExpiresIn - 300));
            return _accessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static PartialResult ParsePartial(string? msg)
    {
        try
        {
            return (msg is null ? null : JsonSerializer.Deserialize<PartialResult>(msg)) ?? new PartialResult();
        }
        catch (JsonException)
        {
            return new PartialResult();
        }
    }

    private sealed class OAuthResponse
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    }

    private sealed class PushResponse
    {
        [JsonPropertyName("code")] public string? Code { get; set; }
        [JsonPropertyName("msg")] public string? Msg { get; set; }
    }

    private sealed class PartialResult
    {
        [JsonPropertyName("success")] public int Success { get; set; }
        [JsonPropertyName("failure")] public int Failure { get; set; }
        [JsonPropertyName("illegal_tokens")] public List<string>? IllegalTokens { get; set; }
    }
}
