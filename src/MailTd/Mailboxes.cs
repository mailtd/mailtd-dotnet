using System.Text.Json;
using static MailTd.ApiPath;

namespace MailTd;

/// <summary>Personal mailboxes and their verified custom domains.</summary>
public sealed class Mailboxes
{
    private readonly Transport _api;
    internal Mailboxes(Transport api) => _api = api;

    private sealed record DomainList(MailboxDomain[] Domains);
    private sealed record PersonalDomain(string Id, string Domain, string VerifyStatus);
    private sealed record PersonalDomains(PersonalDomain[] Domains);
    private sealed record UserStatus(string Status, bool? Downgraded);

    public async Task<IReadOnlyList<MailboxDomain>> ListSystemDomainsAsync(CancellationToken cancellationToken = default)
    {
        var result = await _api.GetAsync<DomainList>("system-domains", cancellationToken).ConfigureAwait(false);
        if (result.Domains is null || result.Domains.Any(d => string.IsNullOrWhiteSpace(d?.Domain)))
            throw new JsonException("Expected a list of named mailbox domains.");
        return result.Domains;
    }

    /// <summary>Include only the active account's verified domains, without DNS verification secrets.</summary>
    public async Task<IReadOnlyList<MailboxDomain>> ListAvailableDomainsAsync(CancellationToken cancellationToken = default)
    {
        var system = await ListSystemDomainsAsync(cancellationToken).ConfigureAwait(false);
        if (!_api.IsApiToken) return system;

        var me = await _api.GetAsync<UserStatus>("user/me", cancellationToken).ConfigureAwait(false);
        if (me.Status != "active" || me.Downgraded != false) return system;

        var own = await _api.GetAsync<PersonalDomains>("user/domains", cancellationToken).ConfigureAwait(false);
        if (own.Domains is null) throw new JsonException("Expected a personal domains array.");
        var domains = new List<MailboxDomain>(system);
        var names = new HashSet<string>(system.Select(d => d.Domain), StringComparer.OrdinalIgnoreCase);
        foreach (var row in own.Domains)
        {
            if (row.VerifyStatus != "verified") continue;
            if (string.IsNullOrWhiteSpace(row.Domain)) throw new JsonException("Missing verified domain name.");
            if (names.Add(row.Domain))
                domains.Add(new MailboxDomain(row.Id, row.Domain, false, false, 0, Custom: true));
        }
        return domains;
    }

    public Task<Mailbox> CreateAsync(string address, string password, CancellationToken cancellationToken = default) =>
        WithCredentialsAsync("accounts", address, password, cancellationToken);

    /// <summary>Request a mailbox token without replacing the client's credential.</summary>
    public Task<Mailbox> ExchangeTokenAsync(string address, string password, CancellationToken cancellationToken = default) =>
        WithCredentialsAsync("token", address, password, cancellationToken);

    /// <summary>Reopen a mailbox from the authenticated user's history.</summary>
    public Task<Mailbox> SwitchHistoryMailboxAsync(string accountId, CancellationToken cancellationToken = default) =>
        SessionAsync($"history/mailboxes/{Segment(accountId)}/switch", null, cancellationToken);

    private Task<Mailbox> WithCredentialsAsync(string path, string address, string password, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrEmpty(password);
        return SessionAsync(path, new { address, password }, ct);
    }

    private async Task<Mailbox> SessionAsync(string path, object? body, CancellationToken ct)
    {
        var mailbox = await _api.SendAsync<Mailbox>(HttpMethod.Post, path, body, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(mailbox.Id) || string.IsNullOrWhiteSpace(mailbox.Address) ||
            string.IsNullOrWhiteSpace(mailbox.Token))
            throw new JsonException("Incomplete mailbox session.");
        return mailbox;
    }

    public Task<Mailbox> GetAsync(string accountId, CancellationToken cancellationToken = default) =>
        _api.GetAsync<Mailbox>(Account(accountId), cancellationToken);

    public Task DeleteAsync(string accountId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, Account(accountId), null, cancellationToken);

    public Task ResetPasswordAsync(string accountId, string password, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Put, Account(accountId) + "/reset-password", new { password }, cancellationToken);

    public Task<MailboxPage> ListMessagesAsync(string accountId, int page = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        return _api.GetAsync<MailboxPage>(Query(Messages(accountId), ("page", page)), cancellationToken);
    }

    /// <summary>Poll the first page every two seconds. Existing mail is returned immediately.</summary>
    public async Task<MailboxMessage?> WaitForEmailAsync(string accountId, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout.TotalMilliseconds < 1 || timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        var path = Messages(accountId) + "?page=1";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var page = await _api.GetAsync<MailboxPage>(path, deadline.Token, retry: false).ConfigureAwait(false);
                if (page.Messages.Count != 0) return page.Messages[0];
                await Task.Delay(TimeSpan.FromSeconds(2), deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public Task<MailboxMessage> GetMessageAsync(string accountId, string messageId,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<MailboxMessage>(Message(accountId, messageId), cancellationToken);

    public Task<byte[]> GetSourceAsync(string accountId, string messageId, CancellationToken cancellationToken = default) =>
        _api.GetAsync<byte[]>(Message(accountId, messageId) + "/source", cancellationToken);

    public Task<byte[]> DownloadAttachmentAsync(string accountId, string messageId, int index,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return _api.GetAsync<byte[]>($"{Message(accountId, messageId)}/attachments/{index}", cancellationToken);
    }

    public Task MarkReadAsync(string accountId, string messageId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Put, Message(accountId, messageId) + "/read", null, cancellationToken);

    public Task<JsonElement> MarkReadAsync(string accountId, IReadOnlyList<string> ids,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(ids));
        return _api.WriteAsync(HttpMethod.Put, Messages(accountId) + "/read", new { ids }, cancellationToken);
    }

    public Task<JsonElement> MarkAllReadAsync(string accountId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Put, Messages(accountId) + "/read", new { all = true }, cancellationToken);

    public Task DeleteMessageAsync(string accountId, string messageId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, Message(accountId, messageId), null, cancellationToken);

    public Task<JsonElement> ClearMessagesAsync(string accountId, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, Messages(accountId), null, cancellationToken);

    public Task<JsonElement> GetMeAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("user/me", cancellationToken);

    public Task<JsonElement> ListAccountsAsync(string? cursor = null, string? search = null,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(Query("user/accounts", ("cursor", cursor), ("q", search)), cancellationToken);

    public Task<JsonElement> ListHistoryAsync(string? cursor = null, string? search = null, int? pageSize = null,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(Query("history/mailboxes", ("cursor", cursor), ("q", search),
            ("page_size", pageSize)), cancellationToken);

    public Task<JsonElement> ListCustomDomainsAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>("user/domains", cancellationToken);

    public Task<JsonElement> AddCustomDomainAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, "user/domains", new { domain }, cancellationToken);

    public Task<JsonElement> VerifyCustomDomainAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, $"user/domains/{Segment(id)}/verify", null, cancellationToken);

    public Task DeleteCustomDomainAsync(string id, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, $"user/domains/{Segment(id)}", null, cancellationToken);

    private static string Account(string id) => $"accounts/{Segment(id)}";
    private static string Messages(string accountId) => Account(accountId) + "/messages";
    private static string Message(string accountId, string id) => Messages(accountId) + "/" + Segment(id);
}
