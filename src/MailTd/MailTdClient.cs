using System.Reflection;

namespace MailTd;

/// <summary>Thread-safe client for the Mail.td HTTP API v2. Reuse one instance per credential.</summary>
public sealed class MailTdClient
{
    public static Uri DefaultBaseUri { get; } = new("https://api.mail.td/api/v2/");

    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    internal static readonly string UserAgent = "mailtd-dotnet/" + typeof(MailTdClient).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public Mailboxes Mailboxes { get; }
    public CatchAll CatchAll { get; }
    public Webhooks Webhooks { get; }
    public Tokens Tokens { get; }
    public Workspace Workspace { get; }

    /// <summary>
    /// Supply the token without the Bearer prefix. An injected HTTP client remains owned by the caller.
    /// Pass an origin, gateway prefix, or full API v2 URL as the base URI.
    /// </summary>
    public MailTdClient(string token, HttpClient? httpClient = null, Uri? baseUri = null,
        TimeSpan? timeout = null, int maxRetries = 3)
        : this(httpClient, baseUri, timeout, maxRetries, ValidateToken(token)) { }

    /// <summary>Create a client without credentials. Use an HTTP client without default authorization.</summary>
    public static MailTdClient Guest(HttpClient? httpClient = null, Uri? baseUri = null,
        TimeSpan? timeout = null, int maxRetries = 3) =>
        new(httpClient, baseUri, timeout, maxRetries, null);

    /// <summary>Create a random mailbox on a system domain. Guests solve proof of work automatically.</summary>
    public Task<QuickMailbox> QuickAsync(CancellationToken cancellationToken = default) =>
        Mailboxes.CreateRandomAsync(cancellationToken);

    private static string ValidateToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (token.Any(char.IsWhiteSpace))
            throw new ArgumentException("Supply a token without the Bearer prefix.", nameof(token));
        return token;
    }

    private MailTdClient(HttpClient? httpClient, Uri? baseUri, TimeSpan? timeout, int maxRetries, string? token)
    {
        if (maxRetries is < 0 or > 10)
            throw new ArgumentOutOfRangeException(nameof(maxRetries));

        var limit = timeout ?? TimeSpan.FromSeconds(30);
        if (limit < TimeSpan.FromMilliseconds(1) || limit.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));

        var api = new Transport(httpClient ?? SharedClient, token,
            NormalizeBaseUri(baseUri ?? httpClient?.BaseAddress ?? DefaultBaseUri), limit, maxRetries);

        Mailboxes = new Mailboxes(api);
        CatchAll = new CatchAll(api);
        Webhooks = new Webhooks(api);
        Tokens = new Tokens(api);
        Workspace = new Workspace(api);
    }

    private static Uri NormalizeBaseUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Use an absolute HTTP(S) URL without credentials, query or fragment.", nameof(uri));

        var path = uri.AbsolutePath.TrimEnd('/');
        while (path.EndsWith("/api/v2/api/v2", StringComparison.Ordinal))
            path = path[..^7];
        if (!path.EndsWith("/api/v2", StringComparison.Ordinal))
            path += path.EndsWith("/api", StringComparison.Ordinal) ? "/v2" : "/api/v2";
        return new Uri(uri.GetLeftPart(UriPartial.Authority) + path + "/");
    }
}
