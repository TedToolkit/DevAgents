// -----------------------------------------------------------------------
// <copyright file="ProviderClientOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Options;

public sealed class ProviderClientOptions
{
    public const string SECTION_NAME = "Providers";

    public TimeSpan GitHubApiTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public TimeSpan GitHubRepositoryTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan GitLabApiTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan GitCommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan RateLimitFallbackDelay { get; set; } = TimeSpan.FromMinutes(1);

    public int GitLabIssueBatchSize { get; set; } = 20;

    public TimeSpan TokenRefreshLeadTime { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan SharedAvatarCacheDuration { get; set; } = TimeSpan.FromMinutes(5);

    public int MaxSharedAvatars { get; set; } = 128;

    public int MaxAvatarImageBytes { get; set; } = 512 * 1024;

    public TimeSpan AvatarRequestTimeout { get; set; } = TimeSpan.FromSeconds(3);
}