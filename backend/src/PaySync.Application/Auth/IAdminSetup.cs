namespace PaySync.Application.Auth;

public interface IAdminSetup
{
    /// <summary>Creates the first admin. Returns the error codes; empty means it was created.</summary>
    Task<IReadOnlyList<string>> CreateFirstAdminAsync(string email, string password, CancellationToken ct);
}
