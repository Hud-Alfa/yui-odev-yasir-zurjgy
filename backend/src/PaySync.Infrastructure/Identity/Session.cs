namespace PaySync.Infrastructure.Identity;

/// <summary>Server side of one JWT; <see cref="Id"/> is its <c>sid</c> claim.</summary>
public sealed class Session
{
    public const string LogoutReason = "Logout";

    public required Guid Id { get; init; }

    public required Guid UserId { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevocationReason { get; set; }
}
