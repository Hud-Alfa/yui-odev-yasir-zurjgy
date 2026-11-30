namespace PaySync.Infrastructure.Identity;

public sealed class VerificationCode
{
    public required Guid Id { get; init; }

    public required Guid UserId { get; init; }

    public required VerificationPurpose Purpose { get; init; }

    public required byte[] CodeHash { get; init; }

    public required string CodeKeyId { get; init; }

    public short FailedAttempts { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public DateTimeOffset? InvalidatedAt { get; set; }
}

// Stored by name; the names must match the check constraint on verification_codes.purpose.
public enum VerificationPurpose
{
    EmailVerification,
    PinSetup,
}
