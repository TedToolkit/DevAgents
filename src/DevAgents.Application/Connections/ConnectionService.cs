// -----------------------------------------------------------------------
// <copyright file="ConnectionService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;

namespace DevAgents.Application.Connections;

internal sealed class ConnectionService(
    IConnectionCatalogStore store,
    IHostCredentialStore credentials,
    IEnumerable<IProjectProvider> providers,
    IGitHubDeviceAuthClient? githubDeviceAuth,
    ProviderClientOptions? providerOptions = null,
    FileLockOptions? fileLockOptions = null)
{
    internal const string BUSY_MESSAGE = "Connections are being updated by another DevAgents process. Try again shortly.";

    /// <summary>Local work queues before the timeout for competing processes begins.</summary>
    private static readonly ConditionalWeakTable<IConnectionCatalogStore, SemaphoreSlim> _catalogGates = [];

    private readonly SemaphoreSlim _catalogGate = _catalogGates.GetValue(store, static _ => new(1, 1));

    private readonly ProviderClientOptions _providerOptions = providerOptions ?? new();

    private readonly FileLockOptions _fileLockOptions = fileLockOptions ?? new();

    private readonly Dictionary<RepositoryPlatform, IProjectProvider> _providers = providers.ToDictionary(item => item.Platform);

    public IProjectProvider Provider(RepositoryPlatform platform)
    {
        return _providers.TryGetValue(platform, out var provider)
            ? provider
            : throw new InvalidOperationException($"The {platform} repository provider is unavailable.");
    }

    public Task<ConnectionCatalog> ReadAsync(in CancellationToken cancellationToken)
    {
        return store.ReadAsync(cancellationToken);
    }

    public async Task<IConnectionCatalogClaim> ClaimAsync(CancellationToken cancellationToken)
    {
        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return await ClaimWhileGatedAsync(true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IConnectionCatalogClaim> ClaimForUpdateAsync(CancellationToken cancellationToken)
    {
        // Connection edits may hold the workspace gate that an active reader needs for its final authority check.
        if (!await _catalogGate.WaitAsync(_fileLockOptions.LockTimeout, cancellationToken).ConfigureAwait(false))
        {
            throw new IOException(BUSY_MESSAGE);
        }

        return await ClaimWhileGatedAsync(true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IConnectionCatalogClaim> ClaimWhileGatedAsync(bool retry, CancellationToken cancellationToken)
    {
        try
        {
            var claim = retry
                ? await ClaimWithRetryAsync(cancellationToken).ConfigureAwait(false)
                : await store.ClaimAsync(cancellationToken).ConfigureAwait(false);
            return new LocalClaim(claim, _catalogGate);
        }
        catch
        {
            _catalogGate.Release();
            throw;
        }
    }

    private async Task<IConnectionCatalogClaim> ClaimWithRetryAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.Add(_fileLockOptions.LockTimeout);
        while (true)
        {
            try
            {
                return await store.ClaimAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException exception)
            {
                // The ordinary catalog remains readable while another process owns its exclusive write claim.
                _ = await store.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new IOException(BUSY_MESSAGE, exception);
                }

                await Task.Delay(_fileLockOptions.LockRetryDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task<(CatalogConnection Connection, ProjectRegistration? Project)> ConnectAsync(HostCredential credential,
        bool allowSessionOnly, Guid? reconnect, RepositoryPlatform provider, string? serverAddress, string? displayName,
        Func<CatalogConnection, Task<ProjectRegistration>>? verifySelection, CancellationToken cancellationToken)
    {
        var token = credential.Token;
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var claim = await ClaimForUpdateAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var previous = reconnect is { } id ? Find(claim.Catalog, id) : null;
        provider = previous?.Provider ?? provider;
        var endpoint = previous?.ApiBaseUri ?? ProviderEndpoints.NormalizeApiBaseUri(provider, serverAddress);
        var account = await Provider(provider).VerifyAccountAsync(endpoint, token, cancellationToken).ConfigureAwait(false);
        if (account.Id <= 0 || (previous is not null && previous.AccountId != account.Id))
        {
            throw new InvalidOperationException("Reconnect using the original account, or create a new connection.");
        }

        var profile = await ReadProfileAsync(provider, endpoint, account, token, cancellationToken).ConfigureAwait(false);
        var connection = new CatalogConnection(previous?.Id ?? Guid.NewGuid(), provider, endpoint, account.Id, account.Login,
            Name(displayName, DefaultName(previous, account)), Guid.NewGuid())
        { Profile = profile, };
        var project = verifySelection is null ? null : await verifySelection(connection).ConfigureAwait(false);

        await PublishCredentialAsync(claim, connection, previous, credential, allowSessionOnly, cancellationToken).ConfigureAwait(false);
        return (connection, project);
    }

    public async Task ImportLegacyAsync(ProviderConnection legacy, CancellationToken cancellationToken)
    {
        var claim = await ClaimForUpdateAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        if (claim.Catalog.Connections.Any(item => item.Id == legacy.Id)
            || claim.Catalog.RemovedConnectionIds.Contains(legacy.Id)
            || legacy.Provider != RepositoryPlatform.GitHub || legacy.ApiBaseUri != ProviderEndpoints.GitHubApiBaseUri)
        {
            return;
        }

        var credential = await credentials.ReadLegacyGitHubAsync(legacy.Id, cancellationToken).ConfigureAwait(false);
        if (credential is null)
        {
            return;
        }

        NativeAccount account;
        try
        {
            account = await Provider(legacy.Provider).VerifyAccountAsync(legacy.ApiBaseUri, credential.Token, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProviderReadException)
        {
            return;
        }

        if (account.Id != legacy.AccountId)
        {
            return;
        }

        var connection = new CatalogConnection(legacy.Id, legacy.Provider, legacy.ApiBaseUri, account.Id, account.Login,
            DefaultName(null, account), Guid.NewGuid());
        try
        {
            await PublishCredentialAsync(claim, connection, null, credential, credential.SessionOnly, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HostCredentialUnavailableException)
        {
            // The portable Project can still open and explicitly reconnect when its vault is unavailable.
        }
    }

    public async Task<bool> HydrateProfileAsync(CatalogConnection connection, CancellationToken cancellationToken)
    {
        var credential = await ReadUsableCredentialAsync(connection, cancellationToken).ConfigureAwait(false);
        if (credential is null)
        {
            return false;
        }

        var account = await Provider(connection.Provider).VerifyAccountAsync(connection.ApiBaseUri, credential.Token, cancellationToken)
            .ConfigureAwait(false);
        if (account.Id != connection.AccountId)
        {
            return false;
        }

        var profile = await ReadProfileAsync(connection.Provider, connection.ApiBaseUri, account, credential.Token, cancellationToken)
            .ConfigureAwait(false);
        var claim = await TryClaimCurrentAsync(connection, cancellationToken).ConfigureAwait(false);
        if (claim is null)
        {
            return false;
        }

        await using var lifetime = claim.ConfigureAwait(false);
        var current = Find(claim.Catalog, connection.Id);
        if (current.Profile is not null)
        {
            return false;
        }

        var updated = current with { Profile = profile, LastKnownLogin = account.Login, DisplayName = DefaultName(current, account), };
        await claim.WriteAsync(claim.Catalog with
        {
            Connections = [.. claim.Catalog.Connections.Select(item => item.Id == updated.Id ? updated : item),],
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<ConnectionAccountProfile> ReadProfileAsync(RepositoryPlatform provider, Uri endpoint, NativeAccount account,
        string token, CancellationToken cancellationToken)
    {
        var image = await Provider(provider).ReadAccountAvatarAsync(endpoint, account, token, cancellationToken).ConfigureAwait(false);
        return new(account.DisplayName, image is null ? null : Convert.ToBase64String(image));
    }

    private static string DefaultName(CatalogConnection? previous, NativeAccount account)
    {
        if (previous is not null && previous.DisplayName != previous.LastKnownLogin && previous.DisplayName != previous.Profile?.Nickname)
        {
            return previous.DisplayName;
        }

        return Name(account.DisplayName, account.Login);
    }

    public async Task RenameAsync(Guid id, string displayName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        var claim = await ClaimForUpdateAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var connection = Find(claim.Catalog, id);
        await claim.WriteAsync(claim.Catalog with
        {
            Connections = [.. claim.Catalog.Connections.Select(item => item.Id == id
                ? connection with { DisplayName = displayName.Trim(), } : item),],
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        var claim = await ClaimForUpdateAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var connection = Find(claim.Catalog, id);
        await claim.WriteAsync(claim.Catalog with
        {
            Connections = [.. claim.Catalog.Connections.Where(item => item.Id != id),],
            RemovedConnectionIds = [.. claim.Catalog.RemovedConnectionIds, id,],
        }, cancellationToken).ConfigureAwait(false);
        await RetireAsync(connection.CredentialId).ConfigureAwait(false);
    }

    public async Task<bool> IsCurrentAsync(CatalogConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            var catalog = await store.ReadAsync(cancellationToken).ConfigureAwait(false);
            return Matches(catalog, connection);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The caller owns a matching claim; nonmatching claims are disposed here.")]
    public async Task<IConnectionCatalogClaim?> TryClaimCurrentAsync(CatalogConnection connection, CancellationToken cancellationToken)
    {
        var claim = await TryClaimAsync(cancellationToken).ConfigureAwait(false);
        if (claim is null)
        {
            return null;
        }

        if (Matches(claim.Catalog, connection))
        {
            return claim;
        }

        await claim.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    public async Task<IConnectionCatalogClaim?> TryClaimAsync(CancellationToken cancellationToken)
    {
        if (!await _catalogGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            return await ClaimWhileGatedAsync(false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool Matches(ConnectionCatalog catalog, CatalogConnection connection)
    {
        return catalog.Connections.Any(item => item.Id == connection.Id && item.CredentialId == connection.CredentialId
            && item.Provider == connection.Provider && item.ApiBaseUri == connection.ApiBaseUri
            && item.AccountId == connection.AccountId);
    }

    public async Task<HostCredential?> ReadCredentialAsync(CatalogConnection connection, CancellationToken cancellationToken)
    {
        if (!await IsCurrentAsync(connection, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<HostCredential?> ReadUsableCredentialAsync(CatalogConnection connection, CancellationToken cancellationToken,
        IConnectionCatalogClaim? catalogClaim = null)
    {
        if (catalogClaim is not null && !Matches(catalogClaim.Catalog, connection))
        {
            return null;
        }

        var credential = catalogClaim is null
            ? await ReadCredentialAsync(connection, cancellationToken).ConfigureAwait(false)
            : await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
        if (credential?.ExpiresAt is { } expiresAt && expiresAt <= DateTimeOffset.UtcNow.Add(_providerOptions.TokenRefreshLeadTime)
            && credential.RefreshToken is not null)
        {
            return await RenewCredentialAsync(connection, credential, cancellationToken, catalogClaim).ConfigureAwait(false);
        }

        return credential;
    }

    public async Task<HostCredential?> RenewCredentialAsync(CatalogConnection connection, HostCredential credential,
        CancellationToken cancellationToken, IConnectionCatalogClaim? catalogClaim = null)
    {
        if (connection.Provider != RepositoryPlatform.GitHub || githubDeviceAuth?.IsConfigured != true
            || credential.RefreshToken is null)
        {
            return null;
        }

        if (catalogClaim is not null)
        {
            return Matches(catalogClaim.Catalog, connection)
                ? await RenewClaimedCredentialAsync(connection, credential, cancellationToken).ConfigureAwait(false) : null;
        }

        IConnectionCatalogClaim? claim;
        var deadline = DateTimeOffset.UtcNow.Add(_fileLockOptions.LockTimeout);
        while ((claim = await TryClaimCurrentAsync(connection, cancellationToken).ConfigureAwait(false)) is null)
        {
            if (!await IsCurrentAsync(connection, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new ProviderReadException("GitHub authorization renewal is busy. Refresh to retry.", false, true);
            }

            await Task.Delay(_fileLockOptions.LockRetryDelay, cancellationToken).ConfigureAwait(false);
        }

        await using var lifetime = claim.ConfigureAwait(false);
        return await RenewClaimedCredentialAsync(connection, credential, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HostCredential?> RenewClaimedCredentialAsync(CatalogConnection connection, HostCredential credential,
        CancellationToken cancellationToken)
    {
        var latest = await credentials.ReadAsync(connection.CredentialId, cancellationToken).ConfigureAwait(false);
        if (latest is null || latest.Token != credential.Token || latest.RefreshToken != credential.RefreshToken)
        {
            return latest;
        }

        if (latest.RefreshExpiresAt <= DateTimeOffset.UtcNow)
        {
            return null;
        }

        HostCredential? renewed;
        try
        {
            // GitHub rotates both tokens. Finish persisting the response independently of navigation cancellation.
            renewed = await githubDeviceAuth!.RefreshAsync(latest.RefreshToken!, CancellationToken.None).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            throw new ProviderReadException("GitHub could not renew the account authorization. Refresh to retry.", false, true);
        }

        if (renewed is null)
        {
            return null;
        }

        try
        {
            var sessionOnly = await credentials.SaveAsync(connection.CredentialId, renewed, latest.SessionOnly, CancellationToken.None)
                .ConfigureAwait(false);
            return renewed.WithSessionOnly(sessionOnly);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new ProviderReadException("GitHub renewed the authorization but the credential could not be saved. Reconnect.",
                true, false);
        }
    }

    private async Task PublishCredentialAsync(IConnectionCatalogClaim claim, CatalogConnection connection, CatalogConnection? previous,
        HostCredential credential, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        try
        {
            await credentials.SaveAsync(connection.CredentialId, credential, allowSessionOnly, cancellationToken).ConfigureAwait(false);
            await claim.WriteAsync(claim.Catalog with
            {
                Connections = previous is null
                    ? [.. claim.Catalog.Connections, connection,]
                    : [.. claim.Catalog.Connections.Select(item => item.Id == connection.Id ? connection : item),],
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RetireAsync(connection.CredentialId).ConfigureAwait(false);
            throw;
        }

        if (previous is null)
        {
            return;
        }

        await RetireAsync(previous.CredentialId).ConfigureAwait(false);
    }

    private async Task RetireAsync(Guid credentialId)
    {
        try
        {
            await credentials.DeleteAsync(credentialId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The retired reference remains unreachable from the catalog even if host cleanup fails.
        }
    }

    private static CatalogConnection Find(ConnectionCatalog catalog, Guid id)
    {
        return catalog.Connections.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("Select an available repository connection.");
    }

    private static string Name(string? displayName, string fallback)
    {
        return string.IsNullOrWhiteSpace(displayName) ? fallback : displayName.Trim();
    }

    private sealed class LocalClaim(IConnectionCatalogClaim inner, SemaphoreSlim gate) : IConnectionCatalogClaim
    {
        private int _disposed;

        public ConnectionCatalog Catalog
        {
            get
            {
                return inner.Catalog;
            }
        }

        public Task WriteAsync(ConnectionCatalog catalog, CancellationToken cancellationToken)
        {
            return inner.WriteAsync(catalog, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }
    }
}