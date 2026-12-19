<p align="center">
  <a href="https://mail.td">
    <img src="https://mail.td/logo-readme.svg" width="180" alt="Mail.td">
  </a>
</p>

<p align="center">
  <a href="https://www.nuget.org/packages/MailTd"><img src="https://img.shields.io/nuget/v/MailTd" alt="NuGet Version"></a>
  <a href="https://www.nuget.org/packages/MailTd"><img src="https://img.shields.io/nuget/dt/MailTd" alt="NuGet Downloads"></a>
  <img src="https://img.shields.io/badge/.NET-8%2B-512BD4" alt=".NET 8+">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-4C9A2A" alt="MIT License"></a>
</p>

# Mail.td .NET SDK

Receive mail in a password-protected mailbox or verify your app’s email flows with a private inbox for each test.
Version 3 uses `HttpClient` and `System.Text.Json` from .NET 8 to access the [Mail.td HTTP API v2](https://mail.td/api/v2/docs).
The C# client has no third-party runtime dependencies.

[Installation](#installation) · [Quick mailbox](#quick-mailbox) · [Private inboxes](#private-inboxes) · [Personal mailboxes](#personal-mailboxes) · [Live messages](#live-messages) · [Errors](#errors-and-retries)

## Installation

Requires .NET 8 or later. Install the package from NuGet:

```bash
dotnet add package MailTd
```

The examples use the live API by default. Put an example in `Program.cs` and run `dotnet run`.

## Quick mailbox

The generated password is six characters long and includes uppercase letters, lowercase letters and digits.

Create a random mailbox on the default system domain or the first available one.
The guest client solves proof of work automatically. Use the returned mailbox token to read messages.

```csharp
using MailTd;

var box = await MailTdClient.Guest().QuickAsync();
var reader = new MailTdClient(box.Token);
var page = await reader.Mailboxes.ListMessagesAsync(box.Id);
Console.WriteLine($"{box.Address} has {page.Messages.Count} messages on the first page.");
```

Keep `box.Token` and `box.Password` private. Store the password securely to reopen the mailbox later
with `ExchangeTokenAsync`. Avoid logging the result or serializing it into diagnostics.

For authenticated creation and the examples below, create a personal
[API token](https://mail.td/pro/tokens) with `personal_full` access.
In Bash, enter the token without saving it in shell history.

```bash
read -r -s -p "Mail.td API token: " MAILTD_TOKEN
echo
export MAILTD_TOKEN
```

An authenticated client uses its existing token and skips proof of work. It never falls back to guest
creation. Both paths leave the original client's credentials unchanged.

```csharp
using MailTd;

var token = Environment.GetEnvironmentVariable("MAILTD_TOKEN")
    ?? throw new InvalidOperationException("Set MAILTD_TOKEN.");
var client = new MailTdClient(token);
var box = await client.QuickAsync();
var reader = new MailTdClient(box.Token);
var page = await reader.Mailboxes.ListMessagesAsync(box.Id);
```

For local verification, set `var local = new Uri("http://127.0.0.1:8080/");` and use
`MailTdClient.Guest(baseUri: local)` or `new MailTdClient(token, baseUri: local)`.
Use `new MailTdClient(box.Token, baseUri: local)` for the reader too. The SDK appends `/api/v2/`
if needed. Use only local test credentials with a local server.

## Private inboxes

Mail.td is receive-only. HTTP injection delivers a test message directly to your private inbox.
The example uses a unique address, checks for a routing rule that dropped the message
and verifies the stored subject by message ID. A workspace token with write access also works here.

```csharp
using MailTd;

var token = Environment.GetEnvironmentVariable("MAILTD_TOKEN")
    ?? throw new InvalidOperationException("Set MAILTD_TOKEN.");
var client = new MailTdClient(token);
var inboxes = client.CatchAll;
var hosted = (await inboxes.ListDomainsAsync()).ActiveHostedDomain
    ?? throw new InvalidOperationException("No active hosted domain.");

var inbox = $"invoice-{Guid.NewGuid():N}";
var email = new TestEmail("billing@example.com", "Monthly invoice #1042", Text: "Your invoice is ready.");
var result = await inboxes.InjectEmailAsync(hosted.Domain, inbox, email);
if (result.Dropped || result.Id is null)
    throw new InvalidOperationException("A routing rule dropped the message.");

var message = await inboxes.Message(hosted.Domain, result.Id).GetAsync();
if (message.Subject != email.Subject)
    throw new InvalidOperationException("Unexpected invoice subject.");

Console.WriteLine(message.Subject);
```

On success, the program prints `Monthly invoice #1042`.

To verify SMTP delivery, have your application send to `$"{inbox}@{hosted.Domain}"` instead of injecting
a message. Call `await inboxes.WaitForEmailAsync(hosted.Domain, inbox, seconds: 30)` to wait on the server.
Existing messages return immediately. A completed wait with an empty inbox returns `null`.

## Personal mailboxes

Choose a new password for this mailbox. Keep it separate from your API token.

```bash
read -r -s -p "New mailbox password: " MAILTD_MAILBOX_PASSWORD
echo
export MAILTD_MAILBOX_PASSWORD
```

Each run creates a mailbox that remains available after the program exits.
Send an email with the subject `Hello Mail.td` to the printed address within 60 seconds.
The program prints the subject of the first message it receives.

```csharp
using MailTd;

var token = Environment.GetEnvironmentVariable("MAILTD_TOKEN")
    ?? throw new InvalidOperationException("Set MAILTD_TOKEN.");
var password = Environment.GetEnvironmentVariable("MAILTD_MAILBOX_PASSWORD")
    ?? throw new InvalidOperationException("Set MAILTD_MAILBOX_PASSWORD.");
var client = new MailTdClient(token);
var boxes = client.Mailboxes;
var domain = (await boxes.ListAvailableDomainsAsync()).FirstOrDefault()
    ?? throw new InvalidOperationException("No available mailbox domain.");

var suffix = Guid.NewGuid().ToString("N")[..12];
var account = await boxes.CreateAsync($"qa-{suffix}@{domain.Domain}", password);
Console.WriteLine($"Send a test email to {account.Address}");

var first = await boxes.WaitForEmailAsync(account.Id, TimeSpan.FromSeconds(60));
if (first is null)
{
    Console.WriteLine($"No message arrived. Check mailbox {account.Id} later.");
    return;
}

var message = await boxes.GetMessageAsync(account.Id, first.Id);
Console.WriteLine(message.Subject);
```

`ListAvailableDomainsAsync` includes eligible system domains and your own verified custom domains.
Personal mailboxes poll page one every two seconds. Use `GetSourceAsync` or `DownloadAttachmentAsync`
to retrieve the original bytes.

To reopen a mailbox, call `await boxes.ExchangeTokenAsync(account.Address, password)` with its address and password.
For a mailbox in your personal history, use `await boxes.SwitchHistoryMailboxAsync(account.Id)`.
Both return a mailbox token and leave the current client unchanged. Use a separate client
for the mailbox token and keep it out of logs.

## Live messages

With a workspace or personal API token, use `await foreach` for private inbox notifications over SSE.
The following loop watches the `qa` inbox across active workspace domains. Supply an exact domain
instead of `"private"` to narrow the subscription.

```csharp
using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
try
{
    await foreach (var item in client.CatchAll.StreamMessagesAsync("private", "qa", stop.Token))
    {
        Console.WriteLine(item.Id);
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    Console.WriteLine("Subscription stopped.");
}
```

Breaking the loop or cancelling the token releases the connection. An unexpected disconnect raises
an exception. A server drain raises `MailTdException` with code `reconnect` and a `retry_ms` hint in
`Details`. The caller controls reconnection. Check the inbox for missed deliveries and deduplicate
by message ID after reconnecting.

## API guide

| Entry point | Operations |
| --- | --- |
| `client.QuickAsync()` | Create a random mailbox and return its ID, address, mailbox token and password |
| `client.Mailboxes` | Manage personal mailboxes, messages, attachments and custom domains |
| `client.CatchAll` | List testing domains, inject email, wait for messages and run SMTP load tests |
| `client.CatchAll.Message(domain, id)` | Read headers, links, text, HTML, SMTP logs, attachments or the original email |
| `client.CatchAll.Rules(domain)` | Manage routing rules and inspect deliveries |
| `client.Webhooks` | Manage outbound webhooks, inbound endpoints and signing secrets |
| `client.Workspace` | Manage team members and read usage and plan information |
| `client.Tokens` | Create personal or scoped tokens, inspect access and revoke credentials |

Message reads return typed models. Configuration methods that return `JsonElement` use the field names
from the [HTTP API v2 reference](https://mail.td/api/v2/docs). For partial updates, pass an anonymous
object with only the fields you want to change. For example, `new { Name = "QA" }` preserves a webhook's
domain binding, while `new { DomainId = (long?)null }` clears it.

For private inbox pagination, pass `new InboxQuery { Limit = 25 }` to `ListMessagesAsync`.
Read `page.Messages` and supply `page.NextCursor` as `Cursor` until it is absent or empty.
Use either `Cursor` or `Skip`. A query with `DeleteAfter` schedules deletion of the returned messages.

SMTP load tests count messages and discard their contents. Use the returned `RecipientPrefix`
or `HeaderToken` only for test traffic. Pass `SessionId` to `StopLoadTestAsync` so a delayed stop
cannot end a newer test.

## Errors and retries

Reuse a `MailTdClient` per credential. An injected `HttpClient` remains owned by the caller.
Use a dedicated handler with automatic redirects and cookies disabled. The default transport already
does this. A custom client's timeout can shorten the SDK's deadline.

- `MailTdException` exposes `StatusCode`, `Code`, `RequestId`, `RetryAfter` and `Details`. A terminal
  SSE event can have status 200 because the HTTP stream was already open.
- Caller cancellation raises `OperationCanceledException`. A private long poll returns `null` only after
  an empty result. Transport failures and malformed JSON are surfaced to the caller.
- The default per-attempt timeout is 30 seconds. A private long poll reserves at least the requested
  wait plus 10 seconds for transport. SSE uses the timeout for connection setup.
- `QuickAsync` accepts a cancellation token and never retries HTTP or network failures. Only an explicit
  guest proof challenge triggers another attempt, up to three times, with a one-second wait before each new proof.
- By default the SDK retries read-only GET requests up to three times on HTTP 429 or 503. It honors `Retry-After`
  or `RateLimit-Reset` and surfaces cooldowns over 30 seconds immediately. Without a hint, delays
  start at 500 ms and double. Writes, reads with deletion, mailbox polling and SSE are never
  automatically replayed. Set `maxRetries: 0` to disable retries.

### Troubleshooting

| Symptom | What to check |
| --- | --- |
| HTTP 400 on mailbox creation | Use 1–20 characters before `@`. Use lowercase ASCII letters, digits, dots, underscores or hyphens. Start and end with a letter or digit. |
| HTTP 401 or 403 | Check which token the client uses. A scoped workspace token only covers its workspace. |
| HTTP 429 on creation | Space creation attempts at least one second apart, including failed attempts. Respect the server's retry delay. |
| No message arrived | Check the recipient address and read the same mailbox again. Running the entire example creates a different address. |

## Development

Run `dotnet test -c Release` from the SDK directory. Tests use an in-memory HTTP handler with
no production credentials or email delivery.

## License

[MIT](LICENSE)
