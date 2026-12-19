using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MailTd;

internal sealed class Transport(HttpClient http, string? token, Uri baseUri, TimeSpan timeout, int maxRetries)
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    internal bool IsGuest => token is null;
    internal bool IsApiToken => token is not null && (token.StartsWith("td_", StringComparison.Ordinal) ||
                                                       token.StartsWith("tm_pro_", StringComparison.Ordinal));

    internal Task<T> GetAsync<T>(string path, CancellationToken ct, TimeSpan? minimumTimeout = null,
        bool retry = true) =>
        SendAsync<T>(HttpMethod.Get, path, null, ct, minimumTimeout, retry);

    internal Task<JsonElement> WriteAsync(HttpMethod method, string path, object? body, CancellationToken ct) =>
        SendAsync<JsonElement>(method, path, body, ct);

    internal async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct,
        TimeSpan? minimumTimeout = null, bool retry = false) =>
        (await SendWithStatusAsync<T>(method, path, body, ct, minimumTimeout, retry).ConfigureAwait(false)).Body;

    internal async Task<(HttpStatusCode Status, T Body)> SendWithStatusAsync<T>(
        HttpMethod method, string path, object? body, CancellationToken ct,
        TimeSpan? minimumTimeout = null, bool retry = false)
    {
        var limit = minimumTimeout > timeout ? minimumTimeout.Value : timeout;
        var allowRetry = method == HttpMethod.Get && retry;
        var accept = typeof(T) == typeof(byte[]) ? "*/*" : typeof(T) == typeof(string) ? "text/*" : "application/json";

        for (int attempt = 0; ; attempt++)
        {
            TimeSpan delay;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(limit);
                try
                {
                    using var request = Request(method, path, accept, body);
                    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                        deadline.Token).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                        return (response.StatusCode, await ReadAsync<T>(response, deadline.Token).ConfigureAwait(false));

                    var hint = RetryAfter(response);
                    delay = hint ?? TimeSpan.FromMilliseconds(Math.Min(30_000, 500 << attempt));
                    if (!allowRetry || attempt >= maxRetries || delay > TimeSpan.FromSeconds(30) ||
                        response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
                        throw await ErrorAsync(response, hint, deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
                {
                    throw new TimeoutException($"Mail.td request exceeded {limit}.", ex);
                }
            }

            // Release the previous response before sleeping. Only a read-only request can reach here.
            await Task.Delay(delay, ct).ConfigureAwait(false);
        }
    }

    internal async Task<HttpResponseMessage> OpenStreamAsync(string path, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, path, "text/event-stream", null);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            deadline.Token).ConfigureAwait(false);
        try
        {
            if (!response.IsSuccessStatusCode)
                throw await ErrorAsync(response, RetryAfter(response), deadline.Token).ConfigureAwait(false);
            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected text/event-stream from the inbox.");
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, string accept, object? body)
    {
        if (IsGuest && http.DefaultRequestHeaders.Contains("Authorization"))
            throw new InvalidOperationException("Guest requests require an HttpClient without default authorization.");

        var request = new HttpRequestMessage(method, new Uri(baseUri, path));
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.UserAgent.ParseAdd(MailTdClient.UserAgent);
        request.Headers.Accept.ParseAdd(accept);
        if (body is byte[] raw)
        {
            request.Content = new ByteArrayContent(raw);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("message/rfc822");
        }
        else if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }
        return request;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (typeof(T) == typeof(byte[]))
            return (T)(object)await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (typeof(T) == typeof(string))
            return (T)(object)await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent && typeof(T) == typeof(JsonElement))
            return default!;

        var value = await response.Content.ReadFromJsonAsync<T>(Json, ct).ConfigureAwait(false);
        if (value is null || value is JsonElement { ValueKind: JsonValueKind.Null })
            throw new JsonException("Expected a non-null Mail.td response.");
        return value;
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var hint = response.Headers.RetryAfter;
        if (hint?.Delta is { } delta) return delta;
        if (hint?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        if (response.Headers.TryGetValues("RateLimit-Reset", out var values) &&
            uint.TryParse(values.FirstOrDefault(), out var seconds))
            return TimeSpan.FromSeconds(seconds);
        return null;
    }

    private static async Task<MailTdException> ErrorAsync(HttpResponseMessage response, TimeSpan? retryAfter,
        CancellationToken ct)
    {
        string? id = response.Headers.TryGetValues("X-Request-Id", out var ids) ? ids.FirstOrDefault() : null;
        JsonElement error = default;
        try
        {
            error = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // A proxy can return HTML. Preserve status and request ID without echoing the page.
        }
        return new MailTdException(response.StatusCode, $"http_{(int)response.StatusCode}", error, id, retryAfter);
    }
}
