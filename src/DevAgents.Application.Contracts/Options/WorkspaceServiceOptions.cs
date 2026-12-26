// -----------------------------------------------------------------------
// <copyright file="WorkspaceServiceOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Options;

public sealed class WorkspaceServiceOptions
{
    public const string SECTION_NAME = "Workspace";

    public TimeSpan SchedulerTickInterval { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan CatalogDiskRefreshInterval { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan IdleSyncFallbackInterval { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan PreviewRefreshInterval { get; set; } = TimeSpan.FromMinutes(1);

    public TimeSpan ChatRefreshInterval { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan MetadataCacheDuration { get; set; } = TimeSpan.FromMinutes(30);

    public TimeSpan MetadataMinimumRefreshInterval { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan TransientRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan AttachmentRetryInterval { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan AccountVerificationCacheDuration { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan GroupAvatarCacheDuration { get; set; } = TimeSpan.FromMinutes(30);

    public TimeSpan GroupAvatarRequestTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public int MaxRefreshConcurrency { get; set; } = 8;

    public int MaxMetadataConcurrency { get; set; } = 8;

    public int MaxAvatarConcurrency { get; set; } = 8;

    public int MinParallelism { get; set; } = 4;

    public int MaxParallelism { get; set; } = 12;

    public int ResolveParallelism()
    {
        return Math.Clamp(Environment.ProcessorCount, MinParallelism, Math.Max(MinParallelism, MaxParallelism));
    }
}