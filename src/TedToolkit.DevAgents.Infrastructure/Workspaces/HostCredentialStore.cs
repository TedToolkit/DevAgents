// -----------------------------------------------------------------------
// <copyright file="HostCredentialStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;

using KeySharp;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Connections;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IHostCredentialStore>]
public sealed class HostCredentialStore : IHostCredentialStore
{
    private const string SERVICE = "DevAgents";

    private const string LEGACY_SERVICE = "DevAgents GitHub";

    private const string NAMESPACE = "com.tedtoolkit.devagents";

    private readonly ConcurrentDictionary<Guid, SessionCredential> _session = [];

    private static string Marker(in Guid id)
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "connections",
            id.ToString("D") + ".session");
    }

    public Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = Marker(id) + ".lock";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return Task.FromResult<IAsyncDisposable>(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
    }

    public Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.Run<HostCredential?>(() =>
        {
            if (_session.TryGetValue(id, out var session))
            {
                if (MatchesSession(id, session))
                {
                    return new(session.Token, true);
                }

                _session.TryRemove(id, out _);
            }

            if (File.Exists(Marker(id)))
            {
                return null;
            }

            try
            {
                return new(Keyring.GetPassword(NAMESPACE, SERVICE, id.ToString("D")), false);
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                return null;
            }
        }, cancellationToken);
    }

    public Task<HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.Run<HostCredential?>(() =>
        {
            if (File.Exists(Marker(id)))
            {
                return null;
            }

            try
            {
                // A generic vault entry may be a newer credential from a provider-neutral v1 Workspace.
                if (!string.IsNullOrEmpty(Keyring.GetPassword(NAMESPACE, SERVICE, id.ToString("D"))))
                {
                    return null;
                }
            }
            catch (KeyringException exception) when (exception.Type == ErrorType.NotFound)
            {
                // The original GitHub-only namespace is independently scoped to the public endpoint.
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                return null;
            }

            try
            {
                return new(Keyring.GetPassword(NAMESPACE, LEGACY_SERVICE, id.ToString("D")), false);
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                return null;
            }
        }, cancellationToken);
    }

    public async Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var claim = await ClaimAsync(id, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        return await Task.Run(() =>
        {
            var marker = Marker(id);
            try
            {
                var account = id.ToString("D");
                Keyring.SetPassword(NAMESPACE, SERVICE, account, token);
                TryDeleteLegacy(account);
                if (File.Exists(marker))
                {
                    File.Delete(marker);
                }

                _session.TryRemove(id, out _);
                return false;
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                if (!allowSessionOnly)
                {
                    throw new HostCredentialUnavailableException();
                }

                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);

                // Prevent any copied manifest from resurrecting an older native vault entry after a session-only rotation.
                var generation = Guid.NewGuid().ToString("N");
                File.WriteAllText(marker, generation);
                _session[id] = new(token, generation);
                return true;
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var claim = await ClaimAsync(id, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        await Task.Run(() =>
        {
            _session.TryRemove(id, out _);
            try
            {
                var account = id.ToString("D");
                Keyring.DeletePassword(NAMESPACE, SERVICE, account);
                TryDeleteLegacy(account);
                if (File.Exists(Marker(id)))
                {
                    File.Delete(Marker(id));
                }
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                // Invalidate every local session while preserving the marker that prevents vault fallback.
                if (File.Exists(Marker(id)))
                {
                    File.WriteAllText(Marker(id), Guid.NewGuid().ToString("N"));
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private static bool MatchesSession(in Guid id, SessionCredential credential)
    {
        try
        {
            return File.ReadAllText(Marker(id)) == credential.Generation;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private sealed record SessionCredential(string Token, string Generation);

    private static void TryDeleteLegacy(string account)
    {
        try
        {
            Keyring.DeletePassword(NAMESPACE, LEGACY_SERVICE, account);
        }
        catch (Exception exception) when (IsVaultUnavailable(exception))
        {
            // Ignore missing or unavailable legacy vault entries.
        }
    }

    private static bool IsVaultUnavailable(Exception exception)
    {
        return exception is KeyringException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
            or TypeInitializationException or PlatformNotSupportedException;
    }
}