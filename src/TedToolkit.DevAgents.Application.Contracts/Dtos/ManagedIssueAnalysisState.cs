// -----------------------------------------------------------------------
// <copyright file="ManagedIssueAnalysisState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum ManagedIssueAnalysisState
{
    Missing = 0,

    Ready = 1,

    NeedsInput = 2,

    Stale = 3,

    Failed = 4,
}