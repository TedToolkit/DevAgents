// -----------------------------------------------------------------------
// <copyright file="ReviewNativeThread.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewNativeThread(
    string ThreadId,
    ReviewThreadState State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FilePath,
    ReviewDiffSide Side,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Line,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? OriginalLine,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeAccount? Author,
    IReadOnlyList<ReviewNativeComment> Comments,
    bool IsAuthoredByCurrentUser = false);