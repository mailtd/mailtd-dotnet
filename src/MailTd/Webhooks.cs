using System.Text.Json;
using static MailTd.ApiPath;

namespace MailTd;

/// <summary>Scope is either "mailboxes" or "catchall".</summary>
public sealed record CreateWebhook(string Scope, string Url)
{
    public string? Name { get; init; }
    public string? Kind { get; init; }
    public IReadOnlyList<string>? Events { get; init; }
    public long? DomainId { get; init; }
    public bool? SubscribeAll { get; init; }
}

public sealed class CreateInboundEndpoint
{
    public required long DomainId { get; init; }
    public string Name { get; init; } = "";
    public string HmacProvider { get; init; } = "none";
    public string? SigningSecret { get; init; }
}

/// <summary>Manage outgoing webhooks and incoming HTTP endpoints.</summary>
public sealed class Webhooks
{
    private readonly Transport _api;
    internal Webhooks(Transport api) => _api = api;

    public Task<JsonElement> ListAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("webhooks", cancellationToken);

    public Task<JsonElement> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>($"webhooks/{Segment(id)}", cancellationToken);

    public Task<JsonElement> CreateAsync(CreateWebhook settings, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, "webhooks", settings, cancellationToken);

    /// <summary>Omit DomainId to preserve the binding. Set it to null to clear the binding.</summary>
    public Task<JsonElement> UpdateAsync(string id, object changes, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Put, $"webhooks/{Segment(id)}", changes, cancellationToken);

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, $"webhooks/{Segment(id)}", null, cancellationToken);

    public Task<JsonElement> RotateSecretAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"webhooks/{Segment(id)}/rotate", null, cancellationToken);

    public Task<JsonElement> EnableAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"webhooks/{Segment(id)}/enable", null, cancellationToken);

    public Task<JsonElement> DisableAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"webhooks/{Segment(id)}/disable", null, cancellationToken);

    public Task<JsonElement> ListDeliveriesAsync(string id, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>($"webhooks/{Segment(id)}/deliveries", cancellationToken);

    public Task<JsonElement> TestAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"webhooks/{Segment(id)}/test", null, cancellationToken);

    public Task<JsonElement> ListInboundAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("inbound-endpoints", cancellationToken);

    public Task<JsonElement> GetInboundAsync(string id, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>($"inbound-endpoints/{Segment(id)}", cancellationToken);

    public Task<JsonElement> CreateInboundAsync(CreateInboundEndpoint settings,
        CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, "inbound-endpoints", settings, cancellationToken);

    public Task DeleteInboundAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, $"inbound-endpoints/{Segment(id)}", null, cancellationToken);

    public Task<JsonElement> RotateInboundSecretAsync(string id, string? signingSecret = null,
        CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"inbound-endpoints/{Segment(id)}/rotate",
            signingSecret is null ? null : new { signingSecret }, cancellationToken);
}
