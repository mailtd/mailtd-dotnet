using System.Text.Json;
using static MailTd.ApiPath;

namespace MailTd;

public enum TokenScope { Read, Write, Admin }

/// <summary>Store tokens securely when created. Listing tokens returns metadata only.</summary>
public sealed class Tokens
{
    private readonly Transport _api;
    internal Tokens(Transport api) => _api = api;

    public Task<JsonElement> ListAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("tokens", cancellationToken);

    public Task<JsonElement> GetAsync(string tokenId, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>($"tokens/{Segment(tokenId)}", cancellationToken);

    public Task<JsonElement> CreatePersonalAsync(string name, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, "tokens", new { name, accessMode = "personal_full" }, cancellationToken);

    public Task<JsonElement> CreateScopedAsync(string name, TokenScope scope, CancellationToken cancellationToken = default)
    {
        var payload = new { name, accessMode = "catchall_scoped", scope = scope.ToString().ToLowerInvariant() };
        return _api.WriteAsync(HttpMethod.Post, "tokens", payload, cancellationToken);
    }

    public Task RevokeAsync(string tokenId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, $"tokens/{Segment(tokenId)}", null, cancellationToken);
}
