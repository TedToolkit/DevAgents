// -----------------------------------------------------------------------
// <copyright file="UpdateFeedOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Options;

namespace DevAgents.Application.Updates;

public sealed record UpdateFeedOptions(
    Uri ReleasesApiUri,
    Uri ReleasesPageUri,
    TimeSpan RequestTimeout,
    string CurrentVersion,
    string StateDirectory,
    TimeSpan? CheckInterval = null,
    TimeSpan? MonitorPollInterval = null,
    long? MaxListingBytes = null,
    long? MaxTextBytes = null,
    long? MaxDownloadBytes = null,
    int? MaxRedirects = null,
    int? StreamBufferBytes = null,
    int? FileBufferBytes = null)
{
    private static readonly UpdateServiceOptions _defaults = new();

    public static readonly Uri DefaultReleasesApiUri = new("https://api.github.com/repos/TedToolkit/DevAgents/releases");

    public static readonly Uri DefaultReleasesPageUri = new("https://github.com/TedToolkit/DevAgents/releases");

    public static readonly TimeSpan DefaultTimeout = _defaults.RequestTimeout;

    public static readonly TimeSpan DefaultCheckInterval = _defaults.CheckInterval;

    public static readonly TimeSpan DefaultMonitorPollInterval = _defaults.MonitorPollInterval;

    public TimeSpan EffectiveCheckInterval
    {
        get
        {
            return CheckInterval ?? _defaults.CheckInterval;
        }
    }

    public TimeSpan EffectiveMonitorPollInterval
    {
        get
        {
            return MonitorPollInterval ?? _defaults.MonitorPollInterval;
        }
    }

    public long EffectiveMaxListingBytes
    {
        get
        {
            return MaxListingBytes ?? _defaults.MaxListingBytes;
        }
    }

    public long EffectiveMaxTextBytes
    {
        get
        {
            return MaxTextBytes ?? _defaults.MaxTextBytes;
        }
    }

    public long EffectiveMaxDownloadBytes
    {
        get
        {
            return MaxDownloadBytes ?? _defaults.MaxDownloadBytes;
        }
    }

    public int EffectiveMaxRedirects
    {
        get
        {
            return MaxRedirects ?? _defaults.MaxRedirects;
        }
    }

    public int EffectiveStreamBufferBytes
    {
        get
        {
            return StreamBufferBytes ?? _defaults.StreamBufferBytes;
        }
    }

    public int EffectiveFileBufferBytes
    {
        get
        {
            return FileBufferBytes ?? _defaults.FileBufferBytes;
        }
    }

    public static UpdateFeedOptions FromSettings(
        Uri releasesApiUri,
        Uri releasesPageUri,
        string currentVersion,
        string stateDirectory,
        UpdateServiceOptions settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(
            releasesApiUri,
            releasesPageUri,
            settings.RequestTimeout,
            currentVersion,
            stateDirectory,
            settings.CheckInterval,
            settings.MonitorPollInterval,
            settings.MaxListingBytes,
            settings.MaxTextBytes,
            settings.MaxDownloadBytes,
            settings.MaxRedirects,
            settings.StreamBufferBytes,
            settings.FileBufferBytes);
    }
}