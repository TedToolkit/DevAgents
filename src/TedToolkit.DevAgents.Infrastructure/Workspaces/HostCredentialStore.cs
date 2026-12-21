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
    private const string SERVICE = "DevAgents GitHub";

    private const string NAMESPACE = "com.tedtoolkit.devagents";

    private readonly ConcurrentDictionary<Guid, string> _session = [];

    private static string Marker(in Guid id)
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "connections",
            id.ToString("D") + ".session");
    }

    public Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.Run<HostCredential?>(() =>
        {
            if (_session.TryGetValue(id, out var token))
            {
                return new(token, true);
            }

            if (File.Exists(Marker(id)))
            {
                return null;
            }

            try
            {
                var saved = Keyring.GetPassword(NAMESPACE, SERVICE, id.ToString("D"));
                return new(saved, false);
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                return null;
            }
        }, cancellationToken);
    }

    public Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return Task.Run(() =>
        {
            var marker = Marker(id);
            try
            {
                Keyring.SetPassword(NAMESPACE, SERVICE, id.ToString("D"), token);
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
                    throw new InvalidOperationException("Credential vault unavailable. Allow session-only access or unlock the vault.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(marker)!);

                // Prevent any copied manifest from resurrecting an older native vault entry after a session-only rotation.
                using (File.Create(marker))
                {
                }

                _session[id] = token;
                return true;
            }
        }, cancellationToken);
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            _session.TryRemove(id, out _);
            try
            {
                Keyring.DeletePassword(NAMESPACE, SERVICE, id.ToString("D"));
                if (File.Exists(Marker(id)))
                {
                    File.Delete(Marker(id));
                }
            }
            catch (Exception exception) when (IsVaultUnavailable(exception))
            {
                // The vault may already be unavailable. Keep any marker that prevents reuse.
            }
        }, cancellationToken);
    }

    private static bool IsVaultUnavailable(Exception exception)
    {
        return exception is KeyringException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
            or TypeInitializationException or PlatformNotSupportedException;
    }
}