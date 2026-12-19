using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;

namespace MailTd.Tests;

public sealed partial class ClientTests
{
    private sealed class TestHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            send(request, ct);
    }

    private static HttpClient Mock(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(new TestHandler((request, _) => Task.FromResult(handler(request))))
        {
            BaseAddress = new Uri("https://gateway.example.test/mail/api/v2/")
        };

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task AvailableDomainsIncludeOnlyVerifiedPersonalDomains()
    {
        using var http = Mock(req => req.RequestUri!.AbsolutePath switch
        {
            "/mail/api/v2/system-domains" => Json("""{"domains":[{"domain":"mx.test","default":true}]}"""),
            "/mail/api/v2/user/me" => Json("""{"status":"active","downgraded":false}"""),
            "/mail/api/v2/user/domains" => Json("""
                {"domains":[{"domain":"MX.TEST","verify_status":"verified"},
                            {"domain":"pending.test","verify_status":"pending"},
                            {"domain":"own.test","verify_status":"verified","verify_token":"secret"}]}
                """),
            _ => throw new InvalidOperationException("Unexpected endpoint")
        });
        var client = new MailTdClient("td_test", http);
        var domains = await client.Mailboxes.ListAvailableDomainsAsync();
        Assert.Equal(["mx.test", "own.test"], domains.Select(d => d.Domain));
        Assert.True(domains[0].IsDefault);
        Assert.True(domains[1].Custom);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(domains));
    }

    [Fact]
    public async Task DowngradedAccountsDoNotQueryCustomDomains()
    {
        using var http = Mock(req => req.RequestUri!.AbsolutePath switch
        {
            "/mail/api/v2/system-domains" => Json("""{"domains":[]}"""),
            "/mail/api/v2/user/me" => Json("""{"status":"active","downgraded":true}"""),
            _ => throw new InvalidOperationException("Unexpected custom domain lookup")
        });
        Assert.Empty(await new MailTdClient("td_test", http).Mailboxes.ListAvailableDomainsAsync());
    }

    [Fact]
    public async Task SharedHttpClientDoesNotMixCredentialsBetweenConcurrentCallers()
    {
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            await Task.Yield();
            Assert.Equal("Bearer", req.Headers.Authorization!.Scheme);
            Assert.StartsWith("mailtd-dotnet/3.", req.Headers.UserAgent.ToString());
            Assert.Equal("https://api.mail.td/api/v2/user/me", req.RequestUri!.AbsoluteUri);
            return Json(JsonSerializer.Serialize(new { user = req.Headers.Authorization.Parameter }));
        }));
        var clients = new[] { new MailTdClient("td_a", http), new MailTdClient("td_b", http) };
        await Task.WhenAll(Enumerable.Range(0, 64).Select(async i =>
        {
            var result = await clients[i % 2].Mailboxes.GetMeAsync();
            Assert.Equal(i % 2 == 0 ? "td_a" : "td_b", result.GetProperty("user").GetString());
        }));
        Assert.Null(http.DefaultRequestHeaders.Authorization);
    }

    [Fact]
    public async Task MailboxCreationAndReadingUseDifferentResponseModels()
    {
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Post)
            {
                Assert.Equal("/api/v2/accounts", req.RequestUri!.AbsolutePath);
                using var input = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Assert.Equal("qa-1@mx.test", input.RootElement.GetProperty("address").GetString());
                Assert.Equal("test-password", input.RootElement.GetProperty("password").GetString());
                return Json("""{"id":"a","address":"qa-1@mx.test","token":"private"}""", HttpStatusCode.Created);
            }
            return req.RequestUri!.PathAndQuery switch
            {
                "/api/v2/accounts/a/messages?page=1" =>
                    Json("""{"page":1,"messages":[{"id":"m","is_read":false}]}"""),
                "/api/v2/accounts/a/messages/m" =>
                    Json("""{"id":"m","text_body":"hello","attachments":[{"index":0,"content_type":"image/png"}]}"""),
                _ => throw new InvalidOperationException("Unexpected mailbox request")
            };
        }));
        var boxes = new MailTdClient("td_test", http).Mailboxes;
        var account = await boxes.CreateAsync("qa-1@mx.test", "test-password");
        Assert.DoesNotContain("private", account.ToString());
        var first = await boxes.WaitForEmailAsync(account.Id, TimeSpan.FromSeconds(10));
        Assert.False(first!.IsRead);
        var mail = await boxes.GetMessageAsync(account.Id, first.Id);
        Assert.Equal("hello", mail.TextBody);
        Assert.Equal("image/png", Assert.Single(mail.Attachments!).ContentType);
    }

    [Fact]
    public async Task ReopeningMailboxPreservesClientCredentials()
    {
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("td_test", req.Headers.Authorization!.Parameter);
            if (req.RequestUri!.AbsolutePath == "/api/v2/token")
            {
                using var input = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Assert.Equal("qa-1@mx.test", input.RootElement.GetProperty("address").GetString());
                Assert.Equal("test-password", input.RootElement.GetProperty("password").GetString());
                return Json("""{"id":"a","address":"qa-1@mx.test","token":"login"}""");
            }
            Assert.Equal("/api/v2/history/mailboxes/a/switch", req.RequestUri.AbsolutePath);
            Assert.Null(req.Content);
            return Json("""{"id":"a","address":"qa-1@mx.test","token":"reopened"}""");
        }));
        var boxes = new MailTdClient("td_test", http).Mailboxes;
        var login = await boxes.ExchangeTokenAsync("qa-1@mx.test", "test-password");
        Assert.Equal("login", login.Token);
        var reopened = await boxes.SwitchHistoryMailboxAsync(login.Id);
        Assert.Equal("reopened", reopened.Token);
    }

    [Fact]
    public async Task RejectsIncompleteMailboxSession()
    {
        using var http = Mock(_ => Json("""{"id":"a","address":"qa-1@mx.test"}"""));
        var boxes = new MailTdClient("td_test", http).Mailboxes;
        await Assert.ThrowsAsync<JsonException>(() => boxes.SwitchHistoryMailboxAsync("a"));
    }

    [Fact]
    public async Task ReportsApiReasonAndRequestIdWhenMessageIsAbsent()
    {
        using var http = Mock(_ =>
        {
            var response = Json("""{"error":"local_part too long (max 20)"}""", HttpStatusCode.BadRequest);
            response.Headers.Add("X-Request-Id", "req-1");
            return response;
        });
        var boxes = new MailTdClient("td_test", http).Mailboxes;
        var error = await Assert.ThrowsAsync<MailTdException>(() =>
            boxes.CreateAsync("qa-123456789012345678@mx.test", "test-password"));
        Assert.Contains("local_part too long (max 20)", error.Message);
        Assert.Contains("req-1", error.Message);
        Assert.DoesNotContain("test-password", error.Message);
    }

    [Fact]
    public async Task RawInjectionAndDownloadsPreserveBytes()
    {
        byte[] bytes = [0xff, 0x00, 0x0d, 0x0a, 0x80];
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            if (req.Method == HttpMethod.Post)
            {
                Assert.Equal("/api/v2/domains/mx.test/inboxes/qa%2B1", req.RequestUri!.AbsolutePath);
                Assert.Equal("message/rfc822", req.Content!.Headers.ContentType!.MediaType);
                Assert.Equal(bytes, await req.Content.ReadAsByteArrayAsync(ct));
                return Json("""{"status":"dropped","dropped":true,"to":"qa+1","domain":"mx.test"}""");
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }));
        var client = new MailTdClient("td_test", http);
        var result = await client.CatchAll.InjectRawEmailAsync("mx.test", "qa+1", bytes);
        Assert.True(result.Dropped);
        Assert.Null(result.Id);
        Assert.Equal(bytes, await client.CatchAll.Message("mx.test", "m").DownloadAttachmentAsync("0"));
        Assert.Equal(bytes, await client.Mailboxes.GetSourceAsync("a", "m"));
    }

    [Fact]
    public async Task PrivateInboxesEncodeCursorsAndDistinguishTimeoutFromBadData()
    {
        using var http = Mock(req => req.RequestUri!.PathAndQuery switch
        {
            "/mail/api/v2/domains/private/inboxes/*?cursor=a%2Bb%2F%3D&full=true" =>
                Json("""{"msgs":[{"id":"m","domain":"mx.test","to":"qa","text_plain":"hello"}],"next_cursor":"n"}"""),
            "/mail/api/v2/domains/private/inboxes/qa?limit=1&wait=60s" => Json("""{"msgs":[]}"""),
            _ => Json("{}")
        });
        var ca = new MailTdClient("td_test", http).CatchAll;
        var page = await ca.ListMessagesAsync("private", "*", new InboxQuery { Cursor = "a+b/=", Full = true });
        Assert.Equal("n", page.NextCursor);
        Assert.Equal("hello", Assert.Single(page.Messages).TextPlain);
        Assert.Null(await ca.WaitForEmailAsync("private", "qa", 60));
        await Assert.ThrowsAsync<JsonException>(() => ca.ListMessagesAsync("private", "broken"));
        await Assert.ThrowsAsync<ArgumentException>(() => ca.ListMessagesAsync("private", "qa",
            new InboxQuery { Cursor = "a", Skip = 0 }));
        Assert.Throws<ArgumentException>(() => ca.Message("mx.test", ".."));
    }

    [Fact]
    public async Task RetriesAreLimitedToSafeReads()
    {
        int calls = 0;
        using var http = Mock(_ =>
        {
            calls++;
            if (calls == 3) return Json("""{"domains":[]}""");
            var result = Json("""{"error":"quota_exceeded","message":"Try later"}""", HttpStatusCode.TooManyRequests);
            result.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            result.Headers.Add("X-Request-Id", "req-1");
            return result;
        });

        var client = new MailTdClient("td_test", http);
        Assert.Empty(await client.Mailboxes.ListSystemDomainsAsync());
        Assert.Equal(3, calls);
        var error = await Assert.ThrowsAsync<MailTdException>(() => client.Mailboxes.CreateAsync("qa@mx.test", "pw"));
        Assert.Equal("req-1", error.RequestId);
        Assert.Equal("quota_exceeded", error.Code);
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        await Assert.ThrowsAsync<MailTdException>(() => client.CatchAll.Message("private", "m").ReadAndDeleteAsync("0s"));
        await Assert.ThrowsAsync<MailTdException>(() => client.CatchAll.ListMessagesAsync("private", "qa",
            new InboxQuery { DeleteAfter = "10s" }));
        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task ReturnsLongRetryHintsWithoutReplayingRequest()
    {
        int calls = 0;
        using var http = Mock(_ =>
        {
            calls++;
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("<html>Maintenance</html>")
            };
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(5));
            return response;
        });
        var error = await Assert.ThrowsAsync<MailTdException>(() => new MailTdClient("td_test", http).Mailboxes.GetMeAsync());
        Assert.Equal("http_503", error.Code);
        Assert.Equal(TimeSpan.FromMinutes(5), error.RetryAfter);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CallerCancellationIsNotAnEmptyMailbox()
    {
        using var cts = new CancellationTokenSource();
        int calls = 0;
        using var http = Mock(_ =>
        {
            calls++;
            cts.Cancel();
            return Json("""{"page":1,"messages":[]}""");
        });
        var client = new MailTdClient("td_test", http);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.Mailboxes.WaitForEmailAsync("a", TimeSpan.FromSeconds(60), cts.Token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task LoadTestsAndManagementUseExplicitIdsAndSnakeCase()
    {
        var sent = new List<string>();
        using var http = new HttpClient(new TestHandler(async (req, ct) =>
        {
            sent.Add($"{req.Method} {req.RequestUri!.PathAndQuery} " +
                (req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct)));
            if (req.RequestUri.AbsolutePath.EndsWith("/start"))
                return Json("""{"active":true,"domain":"mx.test","session_id":"s+1","max_rps":100}""");
            if (req.RequestUri.AbsolutePath.EndsWith("/stop"))
                return Json("""
                    {"stopped":true,"final_status":{"domain":"mx.test","active":false,"latency_p95_ms":1.5}}
                    """);
            return req.Method == HttpMethod.Delete ? new HttpResponseMessage(HttpStatusCode.NoContent) : Json("{}");
        }));
        var client = new MailTdClient("td_test", http);
        var session = await client.CatchAll.StartLoadTestAsync("mx.test", 5);
        Assert.Equal(100, session.MaxRps);
        var result = await client.CatchAll.StopLoadTestAsync("mx.test", session.SessionId!);
        Assert.Equal(1.5, result.FinalStatus.LatencyP95Ms);
        await client.CatchAll.Rules("mx.test").EnableAsync("r");
        await client.Webhooks.DeleteAsync("w");
        await client.Webhooks.UpdateAsync("w", new { Name = "Test" });
        await client.Webhooks.UpdateAsync("w", new { DomainId = (long?)null });
        await client.Workspace.UpdateMemberRoleAsync("a", MemberRole.Viewer);
        await client.Tokens.CreateScopedAsync("ci", TokenScope.Read);
        Assert.Contains("POST /api/v2/domains/mx.test/load-test/start {\"duration_minutes\":5}", sent);
        Assert.Contains("POST /api/v2/domains/mx.test/load-test/stop?session_id=s%2B1 ", sent);
        Assert.Contains("POST /api/v2/domains/mx.test/rules/r/enable ", sent);
        Assert.Contains("DELETE /api/v2/webhooks/w ", sent);
        Assert.Contains("PUT /api/v2/webhooks/w {\"name\":\"Test\"}", sent);
        Assert.Contains("PUT /api/v2/webhooks/w {\"domain_id\":null}", sent);
        Assert.Contains("PATCH /api/v2/team/members/a {\"role\":\"viewer\"}", sent);
        Assert.Contains("POST /api/v2/tokens {\"name\":\"ci\",\"access_mode\":\"catchall_scoped\",\"scope\":\"read\"}", sent);
    }
}
