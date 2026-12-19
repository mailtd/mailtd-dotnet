using System.Text.Json;
using static MailTd.ApiPath;

namespace MailTd;

/// <summary>Private email testing, routing rules and SMTP throughput tests.</summary>
public sealed class CatchAll
{
    private readonly Transport _api;
    internal CatchAll(Transport api) => _api = api;

    public Task<TestingDomains> ListDomainsAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<TestingDomains>("domains", cancellationToken);

    public Task<TestingDomain> GetDomainAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.GetAsync<TestingDomain>(DomainPath(domain), cancellationToken);

    public Task<TestingDomain> CreateDomainAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.SendAsync<TestingDomain>(HttpMethod.Post, "domains", new { domain }, cancellationToken);

    public Task<JsonElement> VerifyDomainAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, DomainPath(domain) + "/verify", null, cancellationToken);

    public Task<JsonElement> SwitchDomainModeAsync(string domain, string targetMode,
        CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Post, DomainPath(domain) + "/switch-mode", new { targetMode }, cancellationToken);

    public Task<JsonElement> DeleteDomainAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, DomainPath(domain), null, cancellationToken);

    /// <summary>Use "private" for all active domains and "*" for all inboxes.</summary>
    public Task<InboxPage> ListMessagesAsync(string domain, string inbox, InboxQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var path = InboxPath(domain, inbox);
        TimeSpan? pollTimeout = query?.WaitSeconds is int seconds ? TimeSpan.FromSeconds(seconds + 10L) : null;
        return _api.GetAsync<InboxPage>(query?.Apply(path) ?? path, cancellationToken, pollTimeout,
            retry: query?.DeleteAfter is null);
    }

    /// <summary>One server-side long poll. Returns null if the server reports an empty inbox.</summary>
    public async Task<InboxMessage?> WaitForEmailAsync(string domain, string inbox, int seconds = 30,
        CancellationToken cancellationToken = default)
    {
        var query = new InboxQuery { WaitSeconds = seconds, Limit = 1 };
        var page = await ListMessagesAsync(domain, inbox, query, cancellationToken).ConfigureAwait(false);
        return page.Messages.FirstOrDefault();
    }

    public Task<Injection> InjectEmailAsync(string domain, string inbox, TestEmail email,
        CancellationToken cancellationToken = default) =>
        InjectAsync(domain, inbox, email, cancellationToken);

    public Task<Injection> InjectRawEmailAsync(string domain, string inbox, byte[] rfc822,
        CancellationToken cancellationToken = default) =>
        InjectAsync(domain, inbox, rfc822, cancellationToken);

    private Task<Injection> InjectAsync(string domain, string inbox, object payload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (string.Equals(domain, "private", StringComparison.OrdinalIgnoreCase) || inbox == "*")
            throw new ArgumentException("Injection requires an exact private domain and inbox.");
        return _api.SendAsync<Injection>(HttpMethod.Post, InboxPath(domain, inbox), payload, ct);
    }

    /// <summary>Select a private message without fetching its contents.</summary>
    public PrivateMessage Message(string domain, string id, string? inbox = null)
    {
        var path = inbox is null ? DomainPath(domain) : InboxPath(domain, inbox);
        return new PrivateMessage(_api, $"{path}/messages/{Segment(id)}");
    }

    public Task<JsonElement> DeleteInboxAsync(string domain, string inbox, CancellationToken cancellationToken = default)
    {
        if (inbox == "*") throw new ArgumentException("Use DeleteAllInboxesAsync explicitly.", nameof(inbox));
        return _api.WriteAsync(HttpMethod.Delete, InboxPath(domain, inbox), null, cancellationToken);
    }

    public Task<JsonElement> DeleteAllInboxesAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, DomainPath(domain) + "/inboxes", null, cancellationToken);

    /// <summary>Subscribe to one SSE connection. Breaking the loop closes the response.</summary>
    public IAsyncEnumerable<InboxEvent> StreamMessagesAsync(string domain, string inbox = "*",
        CancellationToken cancellationToken = default)
    {
        var path = DomainPath(domain) + "/stream";
        if (inbox != "*") path += "/" + Segment(inbox);
        return InboxStream.ReadAsync(_api, path, cancellationToken);
    }

    public Rules Rules(string domain) => new(_api, DomainPath(domain) + "/rules");

    public Task<LoadTestStatus> StartLoadTestAsync(string domain, int durationMinutes = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMinutes);
        return _api.SendAsync<LoadTestStatus>(HttpMethod.Post, DomainPath(domain) + "/load-test/start",
            new { durationMinutes }, cancellationToken);
    }

    public Task<LoadTestStatus> GetLoadTestStatusAsync(string domain, CancellationToken cancellationToken = default) =>
        _api.GetAsync<LoadTestStatus>(DomainPath(domain) + "/load-test/status", cancellationToken);

    /// <summary>Specify the session to avoid stopping a newer test on the same domain.</summary>
    public Task<LoadTestResult> StopLoadTestAsync(string domain, string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var path = Query(DomainPath(domain) + "/load-test/stop", ("session_id", sessionId));
        return _api.SendAsync<LoadTestResult>(HttpMethod.Post, path, null, cancellationToken);
    }

    private static string DomainPath(string domain) => $"domains/{Segment(domain)}";
    private static string InboxPath(string domain, string inbox) => $"{DomainPath(domain)}/inboxes/{Segment(inbox)}";
}
