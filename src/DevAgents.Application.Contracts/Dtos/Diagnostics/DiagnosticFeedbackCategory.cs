// -----------------------------------------------------------------------
// <copyright file="DiagnosticFeedbackCategory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum DiagnosticFeedbackCategory
{
    Bug = 0,

    AiQuality = 1,

    UiUx = 2,

    Performance = 3,

    Other = 4,
}