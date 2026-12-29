// -----------------------------------------------------------------------
// <copyright file="ReviewDiffFile.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewDiffFile(
    string Path,
    TaskDeliveryDiffFileStatus Status,
    int Insertions,
    int Deletions,
    bool IsBinary,
    bool IsTruncated,
    string UnifiedDiff,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PreviousPath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Uri? BlobUrl = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notice = null)
{
    public TaskDeliveryDiffFileEntry ToEntry()
    {
        return new(Path, Status, Insertions, Deletions, IsBinary, PreviousPath);
    }
}