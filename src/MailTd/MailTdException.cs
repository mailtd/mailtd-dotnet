using System.Net;
using System.Text.Json;

namespace MailTd;

/// <summary>API failure or terminal SSE event. Transport exceptions and cancellation propagate separately.</summary>
public sealed class MailTdException : HttpRequestException
{
    public string Code { get; }
    public string? RequestId { get; }
    public JsonElement? Details { get; }
    public TimeSpan? RetryAfter { get; }

    internal MailTdException(HttpStatusCode status, string fallback, JsonElement body,
        string? requestId = null, TimeSpan? retryAfter = null)
        : base(Text(body, "message") ?? string.Empty, null, status)
    {
        Code = Text(body, "error") ?? Text(body, "code") ?? fallback;
        RequestId = Text(body, "request_id") ?? requestId;
        RetryAfter = retryAfter;
        if (status == HttpStatusCode.OK)
            Details = body;
        else if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("details", out var details))
            Details = details;
    }

    public override string Message
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(base.Message)) return base.Message;
            var request = RequestId is null ? string.Empty : $", request {RequestId}";
            return $"Mail.td HTTP {(int)StatusCode!} ({Code}{request})";
        }
    }

    private static string? Text(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
