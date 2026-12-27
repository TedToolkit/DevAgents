// -----------------------------------------------------------------------
// <copyright file="TaskPreparationGranularity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskPreparationGranularity
{
    Auto = 0,

    OnePerIssue = 1,

    MergeIntoOne = 2,
}