// -----------------------------------------------------------------------
// <copyright file="ConnectionObservation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ConnectionObservation(ProviderConnection Connection, bool Connected, bool SessionOnly, string? Name = null)
{
    public ConnectionAccountProfile? Profile { get; init; }

    public Guid CredentialGeneration { get; init; }

    public string AccountHandle
    {
        get
        {
            return string.IsNullOrWhiteSpace(Profile?.Nickname) || Profile.Nickname == DisplayName
                ? "@" + Connection.LastKnownLogin : $"@{Connection.LastKnownLogin} · {Profile.Nickname}";
        }
    }

    public string ServerLabel
    {
        get
        {
            return Connection.Provider == RepositoryPlatform.GitLab
                ? Connection.ApiBaseUri.AbsoluteUri : "GitHub";
        }
    }

    public string DisplayName
    {
        get
        {
            return Name ?? Connection.LastKnownLogin;
        }
    }
}