// -----------------------------------------------------------------------
// <copyright file="GitHubApiReleasePayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Updates;

internal sealed record GitHubApiReleasePayload(
    string? TagName,
    Uri? HtmlUrl,
    bool Draft,
    bool Prerelease,
    GitHubApiAssetPayload[]? Assets,
    string? Body);