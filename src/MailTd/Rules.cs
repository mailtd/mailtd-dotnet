using System.Text.Json;
using System.Text.Json.Serialization;
using static MailTd.ApiPath;

namespace MailTd;

public sealed record RuleCondition(string Field, string Operation, string Value);

public sealed record RuleAction(string Action, object? ActionData = null);

/// <summary>Use ALL, ANY or ALWAYS_MATCH as the match type.</summary>
public sealed record CreateRule(string Name, string MatchType, IReadOnlyList<RuleAction> Actions)
{
    public IReadOnlyList<RuleCondition> Conditions { get; init; } = [];
    public bool Enabled { get; init; } = true;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Priority { get; init; }
}

/// <summary>Routing rules scoped to a private domain.</summary>
public sealed class Rules
{
    private readonly Transport _api;
    private readonly string _path;

    internal Rules(Transport api, string path) => (_api, _path) = (api, path);

    public Task<JsonElement> ListAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(_path, cancellationToken);

    public Task<JsonElement> GetAsync(string id, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>($"{_path}/{Segment(id)}", cancellationToken);

    public Task<JsonElement> CreateAsync(CreateRule settings, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, _path, settings, cancellationToken);

    /// <summary>Pass an anonymous object with only the fields to change.</summary>
    public Task<JsonElement> UpdateAsync(string id, object changes, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Put, $"{_path}/{Segment(id)}", changes, cancellationToken);

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, $"{_path}/{Segment(id)}", null, cancellationToken);

    public Task<JsonElement> EnableAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"{_path}/{Segment(id)}/enable", null, cancellationToken);

    public Task<JsonElement> DisableAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"{_path}/{Segment(id)}/disable", null, cancellationToken);

    public Task<JsonElement> ListDeliveriesAsync(string id, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>($"{_path}/{Segment(id)}/deliveries", cancellationToken);
}
