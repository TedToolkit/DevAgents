// -----------------------------------------------------------------------
// <copyright file="TaskOverview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskOverview(PreparedTask Task, PreparedTaskStatus Status, string? Blocker, bool CanQueue = false,
    bool CanPause = false, bool CanCancel = false, bool IsSample = false, bool IsRunning = false);