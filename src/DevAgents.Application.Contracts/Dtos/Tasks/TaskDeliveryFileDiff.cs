// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryFileDiff.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskDeliveryFileDiff(
    string Path,
    bool IsBinary,
    bool IsTruncated,
    int TotalLines,
    string UnifiedDiff,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notice = null);