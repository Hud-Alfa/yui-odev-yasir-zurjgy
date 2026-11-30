using Microsoft.AspNetCore.Identity;
using PaySync.Domain.Users;

namespace PaySync.Infrastructure.Identity;

public sealed class User : IdentityUser<Guid>
{
    /// <summary>Null for admins.</summary>
    public Guid? CustomerId { get; init; }

    public required UserRole Role { get; init; }
}
