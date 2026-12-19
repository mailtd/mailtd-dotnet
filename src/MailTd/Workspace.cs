using System.Text.Json;
using static MailTd.ApiPath;

namespace MailTd;

public enum MemberRole { Admin, Member, Viewer }

/// <summary>Team membership, usage and billing information.</summary>
public sealed class Workspace
{
    private readonly Transport _api;
    internal Workspace(Transport api) => _api = api;

    public Task<JsonElement> ListTeamsAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("teams", cancellationToken);

    public Task<JsonElement> ListMembersAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("team/members", cancellationToken);

    public Task<JsonElement> InviteMemberAsync(string email, MemberRole role,
        CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, "team/members", new { email, role = role.ToString().ToLowerInvariant() },
            cancellationToken);

    public Task<JsonElement> UpdateMemberRoleAsync(string memberId, MemberRole role,
        CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Patch, $"team/members/{Segment(memberId)}",
            new { role = role.ToString().ToLowerInvariant() }, cancellationToken);

    public Task RemoveMemberAsync(string memberId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, $"team/members/{Segment(memberId)}", null, cancellationToken);

    public Task<JsonElement> GetPlanAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("billing/plan", cancellationToken);

    public Task<JsonElement> GetStatsAsync(int days = 30, CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(Query("team/stats", ("days", days)), cancellationToken);
}
