// -----------------------------------------------------------------------
// <copyright file="GitHubDeviceAuthOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Workspaces;

public sealed record GitHubDeviceAuthOptions(string? ClientId = null, string Scope = GitHubDeviceAuthOptions.DEFAULT_SCOPE)
{
    /// <summary>Set to the registered GitHub OAuth App client ID when enabling built-in browser sign-in.</summary>
    public const string DEFAULT_CLIENT_ID = "Ov23liIdMOvaowpPxz11";

    public const string DEFAULT_SCOPE = "repo read:org offline_access";

    internal Uri OAuthBaseUri { get; init; } = new("https://github.com/");
}