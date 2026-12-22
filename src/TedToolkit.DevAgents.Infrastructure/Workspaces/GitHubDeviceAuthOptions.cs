// -----------------------------------------------------------------------
// <copyright file="GitHubDeviceAuthOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

public sealed record GitHubDeviceAuthOptions(string? ClientId = null, string Scope = GitHubDeviceAuthOptions.DefaultScope)
{
    /// <summary>Set to the registered GitHub OAuth App client ID when enabling built-in browser sign-in.</summary>
    public const string DefaultClientId = "Ov23liIdMOvaowpPxz11";

    public const string DefaultScope = "repo read:org";

    internal Uri OAuthBaseUri { get; init; } = new("https://github.com/");
}