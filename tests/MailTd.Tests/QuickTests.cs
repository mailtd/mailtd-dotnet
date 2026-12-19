using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace MailTd.Tests;

public sealed partial class ClientTests
{
    private const string SystemDomains = """{"domains":[{"domain":"mx.test"}]}""";

    [Fact]
    public async Task GuestSolvesProofAndReusesCredentialsOnlyAfterStepUp()
    {
        var origin = new Uri("http://127.0.0.1:8080");
        string? address = null, password = null;
        long firstTimestamp = 0;
        var elapsed = new Stopwatch();
        int posts = 0;
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            Assert.False(req.Headers.Contains("Authorization"));
            if (req.Method == HttpMethod.Get)
            {
                Assert.Equal(new Uri(origin, "/api/v2/system-domains"), req.RequestUri);
                return Json("""
                    {"domains":[{"domain":"paid.test","pro_only":true,"default":true},
                                {"domain":"other.test"},{"domain":"MX.TEST","default":true}]}
                    """);
            }

            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal(new Uri(origin, "/api/v2/accounts"), req.RequestUri);
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var body = json.RootElement;
            Assert.Equal(3, body.EnumerateObject().Count());
            address ??= body.GetProperty("address").GetString();
            password ??= body.GetProperty("password").GetString();
            Assert.Matches(@"^[a-z0-9]{16,20}@mx\.test$", address);
            Assert.Matches("^(?=.*[a-z])(?=.*[A-Z])(?=.*[0-9])[a-zA-Z0-9]{6}$", password);
            Assert.Equal(address, body.GetProperty("address").GetString());
            Assert.Equal(password, body.GetProperty("password").GetString());
            var proof = body.GetProperty("pow");
            long t = proof.GetProperty("t").GetInt64();
            string n = proof.GetProperty("n").GetString()!;
            int d = proof.GetProperty("d").GetInt32();
            Assert.Matches("^[0-9]{1,20}$", n);
            Assert.InRange(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - t, 0, 120);
            Assert.Equal(15 + posts, d);
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{address}{t}{n}"));
            Assert.Equal(0, (hash[0] << 8 | hash[1]) >> (16 - d));

            if (++posts == 1)
            {
                Assert.False(proof.TryGetProperty("token", out _));
                firstTimestamp = t;
                elapsed.Start();
                return Json("""{"status":"retry","required_difficulty":16,"token":"once","expires_at":4102444800}""");
            }
            Assert.Equal(2, posts);
            Assert.True(elapsed.Elapsed >= TimeSpan.FromSeconds(1));
            Assert.True(t > firstTimestamp);
            Assert.Equal("once", proof.GetProperty("token").GetString());
            return Json(JsonSerializer.Serialize(new { id = "a", address, token = "mailbox" }), HttpStatusCode.Created);
        }));

        var result = await MailTdClient.Guest(http, baseUri: origin).QuickAsync();
        Assert.Equal(2, posts);
        Assert.Equal("a", result.Id);
        Assert.Equal(address, result.Address);
        Assert.Equal(password, result.Password);
        Assert.Equal("mailbox", result.Token);
        Assert.DoesNotContain(result.Token, result.ToString());
        Assert.DoesNotContain(result.Password, result.ToString());
        Assert.Null(http.DefaultRequestHeaders.Authorization);
    }

    [Fact]
    public async Task AuthenticatedQuickUsesFirstSystemDomainWithoutProofOrCredentialChanges()
    {
        var origin = new Uri("http://localhost:8080/gateway/api/v2/");
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            if (req.RequestUri == new Uri(origin, "accounts/a/messages?page=1"))
            {
                Assert.Equal("Bearer mailbox", req.Headers.Authorization!.ToString());
                return Json("""{"page":1,"messages":[]}""");
            }
            Assert.Equal("Bearer td_test", req.Headers.Authorization!.ToString());
            if (req.Method == HttpMethod.Get)
            {
                Assert.Equal(new Uri(origin, "system-domains"), req.RequestUri);
                return Json("""{"domains":[{"domain":"first.test"},{"domain":"next.test"}]}""");
            }
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal(new Uri(origin, "accounts"), req.RequestUri);
            using var json = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var body = json.RootElement;
            Assert.Equal(2, body.EnumerateObject().Count());
            var address = body.GetProperty("address").GetString();
            Assert.EndsWith("@first.test", address);
            Assert.Matches("^(?=.*[a-z])(?=.*[A-Z])(?=.*[0-9])[a-zA-Z0-9]{6}$", body.GetProperty("password").GetString());
            return Json(JsonSerializer.Serialize(new { id = "a", address, token = "mailbox" }));
        }));
        var client = new MailTdClient("td_test", http, baseUri: origin);
        var box = await client.QuickAsync();
        var reader = new MailTdClient(box.Token, http, baseUri: origin);
        Assert.Empty((await reader.Mailboxes.ListMessagesAsync(box.Id)).Messages);
        await client.Mailboxes.ListSystemDomainsAsync();
        Assert.Null(http.DefaultRequestHeaders.Authorization);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Bearer token")]
    [InlineData("token\n")]
    public void InvalidTokensCannotSelectGuestMode(string? token) =>
        Assert.ThrowsAny<ArgumentException>(() => new MailTdClient(token!));

    [Fact]
    public async Task GuestRejectsImplicitAuthorization()
    {
        using var http = Mock(_ => throw new Exception("Unexpected request"));
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "other");
        await Assert.ThrowsAsync<InvalidOperationException>(() => MailTdClient.Guest(http).QuickAsync());
        Assert.Equal("other", http.DefaultRequestHeaders.Authorization.Parameter);
    }

    [Theory]
    [InlineData(true, """{"status":"retry","required_difficulty":15,"token":"once"}""")]
    [InlineData(true, """{"status":"retry","required_difficulty":24,"token":"once"}""")]
    [InlineData(true, """{"status":"retry","required_difficulty":16,"token":" "}""")]
    [InlineData(true, """{"status":"retry","required_difficulty":16,"token":"once","id":"a"}""")]
    [InlineData(true, """{"status":"retry","required_difficulty":16,"token":"once","address":"a@mx.test"}""")]
    [InlineData(true, """{"status":"retry","required_difficulty":16,"token":"once"}""", HttpStatusCode.Created)]
    [InlineData(false, """{"status":"retry","required_difficulty":16,"token":"once"}""")]
    [InlineData(false, """{"status":"retry","required_difficulty":16,"token":"once","id":"a","address":"a@mx.test"}""")]
    [InlineData(false, """{"id":"a","address":"a@mx.test"}""")]
    [InlineData(true, """{"id":"a","address":"wrong@mx.test","token":"mailbox"}""")]
    public async Task QuickRejectsInvalidCreationResponses(bool guest, string response, HttpStatusCode status = HttpStatusCode.OK)
    {
        int posts = 0;
        using var http = Mock(req =>
        {
            if (req.Method == HttpMethod.Get) return Json(SystemDomains);
            posts++;
            return Json(response, status);
        });
        var client = guest ? MailTdClient.Guest(http) : new MailTdClient("opaque", http);
        await Assert.ThrowsAsync<JsonException>(() => client.QuickAsync());
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task GuestRequiresAnEligibleSystemDomain()
    {
        using var http = Mock(req =>
        {
            Assert.Equal(HttpMethod.Get, req.Method);
            return Json("""{"domains":[{"domain":"paid.test","pro_only":true},{"domain":"own.test","custom":true}]}""");
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => MailTdClient.Guest(http).QuickAsync());
    }

    [Fact]
    public async Task LostCreationResponseIsNeverReplayed()
    {
        int posts = 0;
        using var http = Mock(req =>
        {
            if (req.Method == HttpMethod.Get) return Json(SystemDomains);
            posts++;
            throw new HttpRequestException("Connection lost");
        });
        await Assert.ThrowsAsync<HttpRequestException>(() => MailTdClient.Guest(http).QuickAsync());
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task GuestStopsAfterThreeStepUps()
    {
        int posts = 0;
        using var http = Mock(req =>
        {
            if (req.Method == HttpMethod.Get) return Json(SystemDomains);
            Assert.InRange(++posts, 1, 4);
            return Json(JsonSerializer.Serialize(new { status = "retry", required_difficulty = 15 + posts, token = $"t{posts}" }));
        });
        await Assert.ThrowsAsync<JsonException>(() => MailTdClient.Guest(http).QuickAsync());
        Assert.Equal(4, posts);
    }

    [Fact]
    public async Task CancellationInterruptsChallengeDelay()
    {
        using var stop = new CancellationTokenSource();
        int posts = 0;
        using var http = Mock(req =>
        {
            if (req.Method == HttpMethod.Get) return Json(SystemDomains);
            posts++;
            stop.CancelAfter(50);
            return Json("""{"status":"retry","required_difficulty":16,"token":"once"}""");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MailTdClient.Guest(http).QuickAsync(stop.Token));
        Assert.Equal(1, posts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QuickDoesNotReplayRateLimitedRequests(bool failLookup)
    {
        int calls = 0;
        using var http = Mock(req =>
        {
            calls++;
            if (!failLookup && req.Method == HttpMethod.Get) return Json(SystemDomains);
            var response = Json("{}", HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            return response;
        });
        var error = await Assert.ThrowsAsync<MailTdException>(() => MailTdClient.Guest(http).QuickAsync());
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.Equal(failLookup ? 1 : 2, calls);
    }
}
