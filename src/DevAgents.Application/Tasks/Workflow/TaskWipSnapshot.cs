// -----------------------------------------------------------------------
// <copyright file="TaskWipSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskWipSnapshot(
    bool HasPatch,
    string? PatchPath,
    string? DiffSummary);