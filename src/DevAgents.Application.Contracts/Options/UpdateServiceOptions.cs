// -----------------------------------------------------------------------
// <copyright file="UpdateServiceOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Options;

public sealed class UpdateServiceOptions
{
    public const string SECTION_NAME = "Updates";

    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromDays(1);

    public TimeSpan MonitorPollInterval { get; set; } = TimeSpan.FromHours(1);

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public long MaxListingBytes { get; set; } = 8L * 1024 * 1024;

    public long MaxTextBytes { get; set; } = 1024L * 1024;

    public long MaxDownloadBytes { get; set; } = 1024L * 1024 * 1024;

    public int MaxRedirects { get; set; } = 6;

    public int StreamBufferBytes { get; set; } = 16384;

    public int FileBufferBytes { get; set; } = 81920;
}