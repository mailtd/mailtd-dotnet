using System.Text.Json;
using System.Text.Json.Serialization;

namespace MailTd;

public sealed record MailboxDomain(
    string Id,
    string Domain,
    [property: JsonPropertyName("default")] bool IsDefault,
    bool ProOnly,
    int SortOrder,
    bool Custom = false);

/// <summary>A newly created mailbox. Keep both the token and generated password private.</summary>
public sealed class QuickMailbox
{
    public required string Id { get; init; }
    public required string Address { get; init; }
    public required string Token { get; init; }
    public required string Password { get; init; }
}

/// <summary>The token returned at creation grants access to this mailbox. Keep it private.</summary>
public sealed class Mailbox
{
    public required string Id { get; init; }
    public required string Address { get; init; }
    public string? Token { get; init; }
    public string? Role { get; init; }
    public long? Quota { get; init; }
    public long? Used { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
}

public sealed record MailboxAttachment(int Index, string Filename, string ContentType, long Size, string? ContentId);

/// <summary>List responses include a preview. GetMessageAsync loads the body and attachment metadata.</summary>
public sealed class MailboxMessage
{
    public required string Id { get; init; }
    public string? Sender { get; init; }
    public string? From { get; init; }
    public string? Subject { get; init; }
    public string? Address { get; init; }
    public string? PreviewText { get; init; }
    public string? TextBody { get; init; }
    public string? HtmlBody { get; init; }
    public bool? IsRead { get; init; }
    public long Size { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public IReadOnlyList<MailboxAttachment>? Attachments { get; init; }
    public JsonElement? AuthResults { get; init; }
}

public sealed record MailboxPage(int Page, IReadOnlyList<MailboxMessage> Messages) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Messages is null) throw new JsonException("Expected a messages array.");
    }
}
