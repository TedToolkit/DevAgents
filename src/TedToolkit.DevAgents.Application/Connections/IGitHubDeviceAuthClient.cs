// -----------------------------------------------------------------------
// <copyright file="IGitHubDeviceAuthClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Connections;

public interface IGitHubDeviceAuthClient
{
    bool IsConfigured { get; }

    Task<string> SignInAsync(IProgress<GitHubDeviceSignInChallenge> challenge, CancellationToken cancellationToken);
}