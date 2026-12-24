// -----------------------------------------------------------------------
// <copyright file="GitHubApiAssetPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Updates;

internal sealed record GitHubApiAssetPayload(
    string? Name,
    Uri? BrowserDownloadUrl,
    long Size);