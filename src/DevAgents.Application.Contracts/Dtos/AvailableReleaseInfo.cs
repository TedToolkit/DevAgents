// -----------------------------------------------------------------------
// <copyright file="AvailableReleaseInfo.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AvailableReleaseInfo(
    string Version,
    string Tag,
    Uri PageUri,
    Uri LinkUri,
    string? AssetName,
    string? ReleaseNotes,
    string? SecuritySummary,
    bool IsPrerelease);