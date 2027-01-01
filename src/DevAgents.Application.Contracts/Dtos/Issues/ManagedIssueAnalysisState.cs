// -----------------------------------------------------------------------
// <copyright file="ManagedIssueAnalysisState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ManagedIssueAnalysisState
{
    Missing = 0,

    Ready = 1,

    NeedsInput = 2,

    Stale = 3,

    Failed = 4,
}