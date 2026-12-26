// -----------------------------------------------------------------------
// <copyright file="IGitHubDeviceAuthClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Connections;

public interface IGitHubDeviceAuthClient
{
    bool IsConfigured { get; }

    Task<HostCredential> SignInAsync(IProgress<GitHubDeviceSignInChallenge> challenge, CancellationToken cancellationToken);

    Task<HostCredential?> RefreshAsync(string refreshToken, CancellationToken cancellationToken);
}