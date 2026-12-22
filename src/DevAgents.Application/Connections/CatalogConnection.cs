// -----------------------------------------------------------------------
// <copyright file="CatalogConnection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Connections;

public sealed record CatalogConnection(Guid Id, RepositoryPlatform Provider, Uri ApiBaseUri, long AccountId,
    string LastKnownLogin, string DisplayName, Guid CredentialId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConnectionAccountProfile? Profile { get; init; }
}