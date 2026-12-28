// -----------------------------------------------------------------------
// <copyright file="RuntimeModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeModel(
    string Id, string DisplayName, IReadOnlyList<string> ReasoningEfforts, string? DefaultReasoningEffort, bool IsDefault,
    bool SupportsImages = false);