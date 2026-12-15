using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace BunnySubSync.Api;

/// <summary>
/// The site's plugin API. Every call returns an <see cref="ApiResult"/>: the
/// outcome is decided by the status alone (see <see cref="ApiResult.OutcomeOf"/>),
/// and no status throws. The body is read only to show its text, and on a 2xx
/// to check it is the JSON the call expects.
/// </summary>
public sealed class ApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient? client;

    /// <summary>What's wrong with the address or the token before anything is
    /// sent: every call then answers with it, and nothing is sent.</summary>
    private readonly ApiOutcome? unusable;

    /// <param name="serverUrl">Trimmed here: a saved config may already hold a
    /// stray space or line break.</param>
    /// <param name="apiToken">Trimmed here too.</param>
    public ApiClient(string serverUrl, string apiToken)
    {
        var address = (serverUrl ?? string.Empty).Trim().TrimEnd('/');
        var token = (apiToken ?? string.Empty).Trim();

        if (!Uri.TryCreate(address + "/", UriKind.Absolute, out var baseAddress)
            || (baseAddress.Scheme != Uri.UriSchemeHttps && baseAddress.Scheme != Uri.UriSchemeHttp))
        {
            unusable = ApiOutcome.NotTheSite;
            return;
        }

        // A token with a line break, another control character or anything
        // outside printable ASCII inside can't be sent as a header: it can
        // only be a bad paste.
        if (token.Length == 0 || token.Any(c => c is < ' ' or > '~'))
        {
            unusable = ApiOutcome.TokenRejected;
            return;
        }

        // Redirects aren't followed: the site never redirects an API call,
        // and a followed one loses the token and turns a POST into a GET, so
        // its answer would say nothing true. A 3xx reads as "not the site".
        client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = baseAddress,
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add("X-Plugin-Version", Plugin.PluginInterface.Manifest.AssemblyVersion.ToString());
    }

    public Task<ApiResult<SyncResponse>> SyncAsync() =>
        SendAsync<SyncResponse>(HttpMethod.Get, "api/plugin/v1/sync", null,
                                "user", "free_companies", "submarines", "salvage_items");

    /// <param name="freeCompanyId">Scope to a specific FC (own or shared), or
    /// null for the key-holder's own default scope.</param>
    public Task<ApiResult<StatsResponse>> StatsAsync(int? freeCompanyId)
    {
        var path = freeCompanyId is { } id
            ? $"api/plugin/v1/stats?free_company_id={id}"
            : "api/plugin/v1/stats";
        return SendAsync<StatsResponse>(HttpMethod.Get, path, null, "totals", "per_submarine", "per_route");
    }

    public Task<ApiResult<PushResponse>> PushAsync(List<PushRow> rows) =>
        SendAsync<PushResponse>(HttpMethod.Post, "api/plugin/v1/deployments", new PushRequest { Deployments = rows },
                                "total", "results");

    /// <summary>POST the game-data dump. 200, 403 and 409 are all normal answers
    /// there: the caller reads the status, and on 200 the body's
    /// <c>status</c>.</summary>
    public Task<ApiResult<GameDataUploadResponse>> UploadGameDataAsync(GameDataUpload upload) =>
        SendAsync<GameDataUploadResponse>(HttpMethod.Post, "api/plugin/v1/gamedata", upload, "status");

    /// <summary>POST changed sub builds and/or sector unlocks.</summary>
    public Task<ApiResult<BuildPushResponse>> PushBuildAsync(BuildPushRequest request) =>
        SendAsync<BuildPushResponse>(HttpMethod.Post, "api/plugin/v1/build", request, "submarines");

    /// <summary>The one path every call takes. <paramref name="expected"/> are
    /// the keys a 2xx body must have to be the site's answer: an address that
    /// isn't the site can answer 200 with a web page, or with JSON of its
    /// own.</summary>
    private async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body, params string[] expected)
        where T : class
    {
        if (client == null)
            return new ApiResult<T> { Outcome = unusable ?? ApiOutcome.NotTheSite };

        HttpResponseMessage? response = null;
        string text;
        try
        {
            using var request = new HttpRequestMessage(method, path);
            if (body != null)
                request.Content = JsonContent.Create(body, body.GetType(), options: JsonOptions);
            response = await client.SendAsync(request).ConfigureAwait(false);
            text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                                       or System.IO.IOException or InvalidOperationException)
        {
            // No answer, or none that could be read: DNS, connection, TLS, a
            // timeout, a connection dropped mid-body.
            response?.Dispose();
            return new ApiResult<T> { Outcome = ApiOutcome.Unreachable };
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            var outcome = ApiResult.OutcomeOf(status);
            var json = TryParse(text);

            T? value = null;
            if (outcome == ApiOutcome.Ok)
            {
                value = json is { ValueKind: JsonValueKind.Object } root && expected.All(key => root.TryGetProperty(key, out _))
                            ? TryDeserialize<T>(text)
                            : null;
                if (value == null)
                    outcome = ApiOutcome.NotTheSite;
            }

            string? errorCode = null, message = null, minVersion = null;
            if (json is { ValueKind: JsonValueKind.Object } obj)
            {
                errorCode = StringOf(obj, "error");
                message = ApiResult.CleanText(StringOf(obj, "message") ?? StringOf(obj, "description"));
                if (outcome == ApiOutcome.UpdateRequired)
                    minVersion = ApiResult.CleanVersion(StringOf(obj, "min_version"));
            }

            var update = HeaderOf(response, "X-Plugin-Update");
            return new ApiResult<T>
            {
                Outcome = outcome,
                Status = status,
                Value = outcome == ApiOutcome.Ok ? value : null,
                ErrorCode = ApiResult.CleanText(errorCode, 64),
                Message = message,
                MinVersion = minVersion,
                RetryAfterSeconds = RetryAfterOf(response),
                UpdateAvailable = update != null,
                UpdateVersion = ApiResult.CleanVersion(update),
                Notice = ApiResult.CleanText(HeaderOf(response, "X-Plugin-Notice")),
            };
        }
    }

    private static JsonElement? TryParse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static T? TryDeserialize<T>(string text) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? StringOf(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? HeaderOf(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static int? RetryAfterOf(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return (int)Math.Clamp(delta.TotalSeconds, 0, int.MaxValue);
        if (retryAfter?.Date is { } date)
            return (int)Math.Clamp((date - DateTimeOffset.UtcNow).TotalSeconds, 0, int.MaxValue);
        return null;
    }

    public void Dispose() => client?.Dispose();
}
