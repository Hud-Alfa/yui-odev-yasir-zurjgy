namespace PaySync.Application.Auth;

public interface IAdminSetup
{
    /// <summary>Hata kodlarını döndürür; boş liste yaratıldı demek.</summary>
    Task<IReadOnlyList<string>> CreateFirstAdminAsync(string email, string password, CancellationToken ct);
}
