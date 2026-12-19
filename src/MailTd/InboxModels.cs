using System.Text.Json;
using System.Text.Json.Serialization;

namespace MailTd;

public sealed class TestingDomain
{
    public long DomainId { get; init; }
    public required string Domain { get; init; }
    public required string Status { get; init; }
    public bool IsHostedSubdomain { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public string? VerifyToken { get; init; }
    public JsonElement? DnsRecords { get; init; }
}

public sealed record TestingDomains(IReadOnlyList<TestingDomain> Domains, int MaxCustomDomains, int CustomDomainsUsed)
    : IJsonOnDeserialized
{
    [JsonIgnore]
    public TestingDomain? ActiveHostedDomain =>
        Domains.FirstOrDefault(d => d.IsHostedSubdomain && d.Status == "active");

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Domains is null) throw new JsonException("Expected a testing domains array.");
    }
}

public sealed record InboxQuery
{
    public string? Cursor { get; init; }
    public int? Skip { get; init; }
    public int? Limit { get; init; }
    public bool? Ascending { get; init; }
    public bool? DecodeSubject { get; init; }
    public bool? Full { get; init; }
    public string? Tag { get; init; }
    public int? WaitSeconds { get; init; }

    /// <summary>Opt in to deletion after reading, e.g. "0s" for immediate deletion. Disables retries.</summary>
    public string? DeleteAfter { get; init; }

    internal string Apply(string path)
    {
        if (Skip.HasValue && Cursor != null)
            throw new ArgumentException("Use either Skip or Cursor.");
        if (Limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(Limit));
        if (Skip is < 0 or > 2000) throw new ArgumentOutOfRangeException(nameof(Skip));
        if (WaitSeconds is < 1 or > 60) throw new ArgumentOutOfRangeException(nameof(WaitSeconds));

        var sort = Ascending switch { true => "ascending", false => "descending", null => null };
        return ApiPath.Query(path, ("cursor", Cursor), ("skip", Skip), ("limit", Limit), ("sort", sort),
            ("decode_subject", DecodeSubject), ("full", Full), ("tag", Tag),
            ("wait", WaitSeconds is int seconds ? $"{seconds}s" : null), ("delete", DeleteAfter));
    }
}

public sealed record InboxPage(string Domain, string To,
    [property: JsonPropertyName("msgs")] IReadOnlyList<InboxMessage> Messages, string? NextCursor)
    : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Messages is null) throw new JsonException("Expected a msgs array.");
    }
}

public sealed record InboxAttachment(string AttId, string Filename, string ContentType,
    string? ContentDisposition, long DecodedSize);

public sealed class InboxMessage
{
    public required string Id { get; init; }
    public long DomainId { get; init; }
    public required string Domain { get; init; }
    public required string To { get; init; }
    public string? From { get; init; }
    public string? Subject { get; init; }
    public long RawSize { get; init; }
    public DateTimeOffset Time { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    public string? TextPlain { get; init; }
    public string? TextHtml { get; init; }
    public JsonElement? Headers { get; init; }
    public IReadOnlyList<InboxAttachment>? Attachments { get; init; }
}

public sealed record TestEmail(string From, string Subject, string? Text = null, string? Html = null,
    IReadOnlyDictionary<string, string>? Headers = null);

public sealed record Injection(string Status, string Domain, string To, string? Id, bool Dropped) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (!Dropped && string.IsNullOrWhiteSpace(Id))
            throw new JsonException("Missing injected message ID.");
    }
}

public sealed record InboxEvent(string Id, long DomainId, string LocalPart, string Sender,
    string Subject, long RawSize, IReadOnlyList<string>? Tags);
