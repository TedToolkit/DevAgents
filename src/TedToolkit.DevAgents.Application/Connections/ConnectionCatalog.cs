// -----------------------------------------------------------------------
// <copyright file="ConnectionCatalog.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Immutable;

namespace TedToolkit.DevAgents.Application.Connections;

public sealed record ConnectionCatalog(int SchemaVersion, long Revision, ImmutableArray<CatalogConnection> Connections,
    ImmutableArray<Guid> RemovedConnectionIds, ImmutableArray<Guid> RetiredCredentialIds)
{
    public const int CURRENT_SCHEMA_VERSION = 1;

    public static ConnectionCatalog Empty()
    {
        return new(CURRENT_SCHEMA_VERSION, 0, [], [], []);
    }

    public static void Validate(ConnectionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.SchemaVersion != CURRENT_SCHEMA_VERSION || catalog.Revision < 0 || catalog.Connections.IsDefault
            || catalog.RemovedConnectionIds.IsDefault || catalog.RetiredCredentialIds.IsDefault
            || catalog.RemovedConnectionIds.Contains(Guid.Empty) || catalog.RetiredCredentialIds.Contains(Guid.Empty))
        {
            throw new InvalidDataException("Unsupported or malformed Connection catalog.");
        }

        var removed = catalog.RemovedConnectionIds.ToHashSet();
        var retired = catalog.RetiredCredentialIds.ToHashSet();
        var identities = new HashSet<Guid>();
        var credentials = new HashSet<Guid>();
        if (removed.Count == catalog.RemovedConnectionIds.Length && retired.Count == catalog.RetiredCredentialIds.Length
            && !catalog.Connections.Any(connection => connection is null
            || connection.Id == Guid.Empty || !identities.Add(connection.Id) || removed.Contains(connection.Id)
            || connection.CredentialId == Guid.Empty || !credentials.Add(connection.CredentialId)
            || retired.Contains(connection.CredentialId)
            || connection.AccountId <= 0 || !Enum.IsDefined(connection.Provider)
            || connection.ApiBaseUri is not { IsAbsoluteUri: true, } || connection.ApiBaseUri.Scheme is not ("https" or "http")
            || !string.IsNullOrEmpty(connection.ApiBaseUri.UserInfo) || !string.IsNullOrEmpty(connection.ApiBaseUri.Query)
            || !string.IsNullOrEmpty(connection.ApiBaseUri.Fragment) || string.IsNullOrWhiteSpace(connection.LastKnownLogin)
            || string.IsNullOrWhiteSpace(connection.DisplayName)))
        {
            return;
        }

        throw new InvalidDataException("Invalid, duplicate or removed application Connection.");
    }

    public static ConnectionCatalog PrepareReplacement(ConnectionCatalog current, ConnectionCatalog replacement)
    {
        ArgumentNullException.ThrowIfNull(current);
        Validate(replacement);
        var removed = replacement.RemovedConnectionIds.ToHashSet();
        if (current.RemovedConnectionIds.Any(id => !removed.Contains(id)))
        {
            throw new InvalidOperationException("A removed Connection cannot be restored.");
        }

        if (!replacement.RetiredCredentialIds.SequenceEqual(current.RetiredCredentialIds))
        {
            throw new InvalidOperationException("Retired credential references cannot be changed explicitly.");
        }

        var connections = replacement.Connections.ToDictionary(item => item.Id);
        var credentials = replacement.Connections.ToDictionary(item => item.CredentialId, item => item.Id);
        var retired = current.RetiredCredentialIds.ToBuilder();
        foreach (var previous in current.Connections)
        {
            if (!connections.TryGetValue(previous.Id, out var next))
            {
                if (!removed.Contains(previous.Id))
                {
                    throw new InvalidOperationException("A removed Connection must retain its removal record.");
                }
            }
            else if (next.Provider != previous.Provider || next.ApiBaseUri != previous.ApiBaseUri || next.AccountId != previous.AccountId)
            {
                throw new InvalidOperationException("A Connection cannot change its provider, server or account.");
            }

            if (!credentials.TryGetValue(previous.CredentialId, out var owner))
            {
                retired.Add(previous.CredentialId);
            }
            else if (owner != previous.Id)
            {
                throw new InvalidOperationException("A credential reference cannot be transferred to another Connection.");
            }
        }

        return replacement with { Revision = checked(current.Revision + 1), RetiredCredentialIds = retired.ToImmutable(), };
    }
}