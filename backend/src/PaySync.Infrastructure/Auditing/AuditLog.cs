using System.Net;
using System.Text.Json;
using PaySync.Application.Auditing;

namespace PaySync.Infrastructure.Auditing;

public sealed class AuditLog
{
    public required Guid Id { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public Guid? ActorUserId { get; init; }

    public required string Action { get; init; }

    public string? EntityType { get; init; }

    public Guid? EntityId { get; init; }

    /// <summary>JSON. Parola, PIN, token, anahtar, e-posta veya istek gövdesi asla girmez.</summary>
    public string? Details { get; init; }

    public required string TraceId { get; init; }

    public IPAddress? ClientIp { get; init; }

    public static AuditLog Create(
        string action,
        DateTimeOffset occurredAt,
        RequestOrigin origin,
        Guid? actorUserId = null,
        (string Type, Guid Id)? entity = null,
        object? details = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OccurredAt = occurredAt,
            ActorUserId = actorUserId,
            Action = action,
            EntityType = entity?.Type,
            EntityId = entity?.Id,
            Details = details is null ? null : JsonSerializer.Serialize(details),
            TraceId = origin.TraceId,
            ClientIp = origin.ClientIp,
        };
}
