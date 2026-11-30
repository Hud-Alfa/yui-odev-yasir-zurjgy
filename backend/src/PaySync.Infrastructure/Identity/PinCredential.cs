namespace PaySync.Infrastructure.Identity;

public sealed class PinCredential
{
    public required Guid UserId { get; init; }

    public string? PinHash { get; set; }

    public string? PinKeyId { get; set; }

    public short FailedAttempts { get; set; }

    public DateTimeOffset? LockedAt { get; set; }

    public DateTimeOffset? ChangedAt { get; set; }
}
