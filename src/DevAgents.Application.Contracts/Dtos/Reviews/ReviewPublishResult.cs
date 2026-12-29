// -----------------------------------------------------------------------
// <copyright file="ReviewPublishResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewPublishResult(
    bool Succeeded,
    bool IsStaleHead,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CurrentRemoteHeadSha,
    ReviewRound Round,
    string Message);