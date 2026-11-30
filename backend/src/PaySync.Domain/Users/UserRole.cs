namespace PaySync.Domain.Users;

// Stored by name; the names must match the check constraint on users.role.
public enum UserRole
{
    Customer,
    Admin,
}
