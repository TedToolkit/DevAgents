// -----------------------------------------------------------------------
// <copyright file="GitHubReleaseRecord.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public sealed record GitHubReleaseRecord(
    string? TagName,
    Uri? HtmlUri,
    bool Draft,
    bool Prerelease,
    IReadOnlyList<GitHubReleaseAssetRecord>? Assets,
    string? Body);