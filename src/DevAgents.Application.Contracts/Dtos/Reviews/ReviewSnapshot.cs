// -----------------------------------------------------------------------
// <copyright file="ReviewSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewSnapshot(
    int PullRequestNumber,
    string BaseSha,
    string HeadSha,
    DateTimeOffset SyncedAt,
    IReadOnlyList<ReviewDiffFile> Files,
    IReadOnlyList<ReviewNativeThread> Threads,
    string Source,
    bool IsAvailable = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartSha = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnavailableReason = null);