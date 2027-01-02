using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Services.RemoteAi;

public enum RemoteAiError
{
    /// <summary>The Web App refused the token.</summary>
    Unauthorized,
    /// <summary>The link does not lead to a working Web App.</summary>
    NotDeployed,
    /// <summary>Google cannot be reached right now.</summary>
    Network,
    /// <summary>The Web App explained the problem: show the message as it is.</summary>
    App
}

public class RemoteAiException(RemoteAiError kind, string message) : Exception(message)
{
    public RemoteAiError Kind { get; } = kind;
}

/// <summary>
/// Talks to the Apps Script Web App. The token only travels in the request body.
/// </summary>
public class RemoteAiClient(HttpClient http, Uri url, string token, Func<TimeSpan, CancellationToken, Task>? delay = null) : IRemoteAiClient
{
    private const int MaxSubmitAttempts = 3;
    private const int MaxRedirects = 5;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Redirects are followed by this class: HttpClient would repeat the body, with the token, after a 307 or 308.
    /// </summary>
    public static HttpClient CreateHttp() => new(new SocketsHttpHandler { AllowAutoRedirect = false });

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    /// <summary>
    /// Read what changed. Not retried here: the caller asks again anyway.
    /// </summary>
    public Task<ViewResult> ViewAsync(string sessionId, long since, CancellationToken ct) =>
        PostAsync<ViewResult>("view", new { SessionId = sessionId, Since = since }, ct);

    /// <summary>
    /// Send a command. Safe to repeat: the Web App runs each command id only once.
    /// </summary>
    public async Task<SubmitResult> SubmitAsync(SubmitRequest request, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await PostAsync<SubmitResult>("submit", request, ct);
            }
            catch (RemoteAiException ex) when (ex.Kind == RemoteAiError.Network && attempt < MaxSubmitAttempts)
            {
                await _delay(TimeSpan.FromSeconds(attempt), ct);
            }
        }
    }

    private async Task<T> PostAsync<T>(string action, object request, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToNode(request, JsonOptions)!.AsObject();
        body["token"] = token;
        body["action"] = action;

        string text = await SendAsync(body.ToJsonString(JsonOptions), ct);

        try
        {
            if (JsonNode.Parse(text) is JsonObject answer)
            {
                if ((bool?)answer["success"] == true) return answer.Deserialize<T>(JsonOptions)!;
                throw ToException((string?)answer["error"]);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // Not an answer of the Web App, e.g. a Google sign-in page
        }

        throw new RemoteAiException(RemoteAiError.NotDeployed, "The answer does not come from the Web App.");
    }

    private async Task<string> SendAsync(string body, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);

        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            var response = await http.PostAsync(url, content, timeout.Token);
            var address = url;

            // Apps Script answers with a redirect to the page that holds the result
            for (int hops = 0; response.StatusCode is HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.Moved; hops++)
            {
                var target = response.Headers.Location is { } location ? new Uri(address, location) : null;
                response.Dispose();
                if (target?.Scheme != Uri.UriSchemeHttps || hops == MaxRedirects) return string.Empty;

                address = target;
                response = await http.GetAsync(address, timeout.Token);
            }

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError)
                    throw new RemoteAiException(RemoteAiError.Network, $"Google answered {(int)response.StatusCode}.");

                return await response.Content.ReadAsStringAsync(timeout.Token);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new RemoteAiException(RemoteAiError.Network, $"Cannot reach Google: {ex.HttpRequestError}.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RemoteAiException(RemoteAiError.Network, "Google did not answer in time.");
        }
    }

    private RemoteAiException ToException(string? error) => error == "unauthorized"
        ? new RemoteAiException(RemoteAiError.Unauthorized, "The Web App refused the token.")
        : new RemoteAiException(RemoteAiError.App, (error ?? "unknown error").Replace(token, "***"));
}
