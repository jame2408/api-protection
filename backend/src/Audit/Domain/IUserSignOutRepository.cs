namespace ApiKeyManagement.Audit.Domain;

public interface IUserSignOutRepository
{
    /// <summary>Runs <paramref name="action"/> in a transaction that no other holder of the subject shares.</summary>
    Task<T> InSubjectScopeAsync<T>(string subject, Func<Task<T>> action, CancellationToken cancel = default);

    Task<UserSignOut?> FindAsync(string subject, CancellationToken cancel = default);

    void Add(UserSignOut signOut);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
