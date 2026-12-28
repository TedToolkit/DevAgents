// -----------------------------------------------------------------------
// <copyright file="ReviewFindingCategory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ReviewFindingCategory
{
    CodeDefect = 0,

    Architecture = 1,

    MissingRequirement = 2,

    MissingVerification = 3,

    ThreadFollowUp = 4,
}