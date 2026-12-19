namespace MailTd;

/// <summary>Statistics for one SMTP test. RecipientPrefix and HeaderToken identify test traffic.</summary>
public sealed class LoadTestStatus
{
    public required bool Active { get; init; }
    public required string Domain { get; init; }
    public string? SessionId { get; init; }
    public string? RecipientPrefix { get; init; }
    public string? HeaderToken { get; init; }
    public ulong TotalMessages { get; init; }
    public ulong TotalBytes { get; init; }
    public double Rps { get; init; }
    public double LatencyP50Ms { get; init; }
    public double LatencyP95Ms { get; init; }
    public double LatencyP99Ms { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }

    // The start response also includes plan limits.
    public int? MaxDurationSecs { get; init; }
    public int? MaxRps { get; init; }
    public long? MaxMsgs { get; init; }
    public int? IdleTimeoutSecs { get; init; }
}

public sealed record LoadTestResult(bool Stopped, LoadTestStatus FinalStatus);
