namespace TedToolkit.DevAgents.Application.Connections;

public interface IHostCredentialStore
{
    Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken);

    Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}