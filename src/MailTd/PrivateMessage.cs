using System.Text.Json;
using static MailTd.ApiPath;

namespace MailTd;

/// <summary>Each operation retrieves only the requested representation.</summary>
public sealed class PrivateMessage
{
    private readonly Transport _api;
    private readonly string _path;

    internal PrivateMessage(Transport api, string path) => (_api, _path) = (api, path);

    public Task<InboxMessage> GetAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<InboxMessage>(_path, cancellationToken);

    public Task<InboxMessage> ReadAndDeleteAsync(string delay, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(delay);
        return _api.GetAsync<InboxMessage>(Query(_path, ("delete", delay)), cancellationToken, retry: false);
    }

    public Task<JsonElement> GetHeadersAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(_path + "/headers", cancellationToken);

    public Task<JsonElement> GetLinksAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(_path + "/links", cancellationToken);

    public Task<JsonElement> GetLinksFullAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(_path + "/linksfull", cancellationToken);

    public Task<JsonElement> GetSmtpLogAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(_path + "/smtplog", cancellationToken);

    public Task<string> GetTextAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<string>(_path + "/text", cancellationToken);

    public Task<string> GetTextPlainAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<string>(_path + "/textplain", cancellationToken);

    public Task<string> GetTextHtmlAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<string>(_path + "/texthtml", cancellationToken);

    public Task<byte[]> GetRawAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<byte[]>(_path + "/raw", cancellationToken);

    public Task<JsonElement> ListAttachmentsAsync(CancellationToken cancellationToken = default) =>
        _api.GetAsync<JsonElement>(_path + "/attachments", cancellationToken);

    public Task<byte[]> DownloadAttachmentAsync(string attachmentId, CancellationToken cancellationToken = default) =>
        _api.GetAsync<byte[]>($"{_path}/attachments/{Segment(attachmentId)}", cancellationToken);

    public Task<JsonElement> DeleteAsync(CancellationToken cancellationToken = default) =>
        _api.WriteAsync(HttpMethod.Delete, _path, null, cancellationToken);
}
