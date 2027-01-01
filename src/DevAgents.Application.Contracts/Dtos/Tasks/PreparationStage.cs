// -----------------------------------------------------------------------
// <copyright file="PreparationStage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum PreparationStage
{
    Waiting = 0,

    CheckingIssues = 1,

    ReadingContext = 2,

    Generating = 3,

    Validating = 4,

    Saving = 5,
}