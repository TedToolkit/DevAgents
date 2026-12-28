// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffSummary.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskDeliveryDiffSummary(
    bool IsAvailable,
    IReadOnlyList<TaskDeliveryDiffFileEntry> Files,
    int TotalInsertions,
    int TotalDeletions,
    string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnavailableReason = null);