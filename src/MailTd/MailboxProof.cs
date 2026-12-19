using System.Buffers.Binary;
using System.Buffers.Text;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace MailTd;

internal sealed class MailboxProof
{
    public long T { get; init; }
    public required string N { get; init; }
    public int D { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Token { get; init; }

    internal static Task<MailboxProof> SolveAsync(string address, int difficulty, string? token, CancellationToken ct) =>
        Task.Run(() => Solve(address, difficulty, token, ct), ct);

    private static MailboxProof Solve(string address, int difficulty, string? token, CancellationToken ct)
    {
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // Reserve 20 decimal digits each for the timestamp and nonce. Reuse both buffers per hash.
        Span<byte> input = new byte[Encoding.UTF8.GetByteCount(address) + 40];
        int length = Encoding.UTF8.GetBytes(address, input);
        Utf8Formatter.TryFormat(timestamp, input[length..], out int digits);
        int prefix = length + digits;
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        for (ulong nonce = 0; ; nonce++)
        {
            if (nonce % 1024 == 0) ct.ThrowIfCancellationRequested();
            Utf8Formatter.TryFormat(nonce, input[prefix..], out int size);
            SHA256.HashData(input[..(prefix + size)], hash);
            if (BitOperations.LeadingZeroCount(BinaryPrimitives.ReadUInt32BigEndian(hash)) >= difficulty)
                return new MailboxProof
                {
                    T = timestamp,
                    N = Encoding.ASCII.GetString(input.Slice(prefix, size)),
                    D = difficulty,
                    Token = token
                };
        }
    }
}
