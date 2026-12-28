// -----------------------------------------------------------------------
// <copyright file="ProjectLocations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectLocations(IReadOnlyList<string> Roots, IReadOnlyList<ProviderConnection> Accounts)
{
    public static ProviderConnection[] ConnectedAccounts(AggregateChatScope scope, IReadOnlyList<ConnectionObservation> connections)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(connections);
        return connections.Where(item => item.Connected).Select(item => item.Connection)
            .Where(item => scope.Provider is null || (item.Provider == scope.Provider
                && RepositoryIdentity.ServerLabel(item.Provider, item.ApiBaseUri).Equals(scope.Server, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }
}