using System.Net;
using System.Text;
using Xunit;

namespace MailTd.Tests;

public sealed class StreamTests
{
    private sealed class FragmentedStream(string frames) : MemoryStream(Encoding.UTF8.GetBytes(frames))
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..1], cancellationToken);
    }

    private sealed class StreamHandler(Stream stream) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("text/event-stream", request.Headers.Accept.Single().MediaType);
            Assert.Equal("/api/v2/domains/private/stream/qa", request.RequestUri!.AbsolutePath);
            var content = new StreamContent(stream);
            content.Headers.ContentType = new("text/event-stream");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    [Theory]
    [InlineData("error", "{\"error\":\"slow_consumer\"}", "slow_consumer")]
    [InlineData("quota_exceeded", "{\"error\":\"quota_exceeded\"}", "quota_exceeded")]
    [InlineData("reconnect", "{\"retry_ms\":1000}", "reconnect")]
    public async Task DistinguishesMailFromControlEvents(string type, string payload, string code)
    {
        const string start = ": ping\r\n\r\nevent: message\r\ndata: {\"id\":\"m\",\r\ndata: \"subject\":\"你好\"}\r\n\r\n";
        using var stream = new FragmentedStream(start + $"event: {type}\ndata: {payload}\n\n");
        using var http = new HttpClient(new StreamHandler(stream));
        var client = new MailTdClient("td_test", http);
        await using var events = client.CatchAll.StreamMessagesAsync("private", "qa").GetAsyncEnumerator();
        Assert.True(await events.MoveNextAsync());
        Assert.Equal("你好", events.Current.Subject);
        var error = await Assert.ThrowsAsync<MailTdException>(() => events.MoveNextAsync().AsTask());
        Assert.Equal(code, error.Code);
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task BreakingIterationReleasesTheConnection()
    {
        using var stream = new FragmentedStream("data: {\"id\":\"m\"}\n\n");
        using var http = new HttpClient(new StreamHandler(stream));
        var client = new MailTdClient("td_test", http);
        await foreach (var message in client.CatchAll.StreamMessagesAsync("private", "qa"))
        {
            Assert.Equal("m", message.Id);
            break;
        }
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task RejectsOversizedFramesBeforeTheNextNewline()
    {
        using var stream = new MemoryStream(new byte[65537]);
        using var http = new HttpClient(new StreamHandler(stream));
        var client = new MailTdClient("td_test", http);
        await using var events = client.CatchAll.StreamMessagesAsync("private", "qa").GetAsyncEnumerator();
        await Assert.ThrowsAsync<InvalidDataException>(() => events.MoveNextAsync().AsTask());
        Assert.False(stream.CanRead);
    }
}
