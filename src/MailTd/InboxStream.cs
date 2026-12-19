using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace MailTd;

internal static class InboxStream
{
    private const int MaxFrameBytes = 64 * 1024;

    internal static async IAsyncEnumerable<InboxEvent> ReadAsync(Transport api, string path,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await api.OpenStreamAsync(path, cancellationToken).ConfigureAwait(false);
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[4096];
        var frame = new byte[MaxFrameBytes];
        int length = 0;
        int lineStart = 0;

        // Keep the limit in wire bytes, including a line split across multiple reads.
        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Mail.td closed the event stream.");

            for (int i = 0; i < read; i++)
            {
                if (length == frame.Length) throw new InvalidDataException("SSE frame exceeds 64 KiB.");
                frame[length++] = buffer[i];
                if (buffer[i] != '\n') continue;

                int lineLength = length - lineStart - 1;
                if (lineLength > 0 && frame[length - 2] == '\r') lineLength--;
                if (lineLength == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var message = ParseFrame(Encoding.UTF8.GetString(frame, 0, lineStart));
                    if (message is not null) yield return message;
                    length = 0;
                }
                lineStart = length;
            }
        }
    }

    private static InboxEvent? ParseFrame(string frame)
    {
        string type = "message";
        using var reader = new StringReader(frame);
        var data = new StringBuilder();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("event:", StringComparison.Ordinal))
                type = line[6..].Trim();
            else if (line.StartsWith("data:", StringComparison.Ordinal))
                data.Append(line.AsSpan(5)).Append('\n');
        }
        if (data.Length == 0) return null;

        if (type is "error" or "quota_exceeded" or "reconnect")
        {
            var payload = JsonSerializer.Deserialize<JsonElement>(data.ToString());
            throw new MailTdException(HttpStatusCode.OK, type, payload);
        }
        if (type != "message") return null;
        var message = JsonSerializer.Deserialize<InboxEvent>(data.ToString(), Transport.Json);
        if (string.IsNullOrWhiteSpace(message?.Id)) throw new JsonException("Missing SSE message ID.");
        return message;
    }
}
