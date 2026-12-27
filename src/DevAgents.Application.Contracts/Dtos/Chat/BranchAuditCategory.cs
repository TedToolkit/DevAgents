// -----------------------------------------------------------------------
// <copyright file="BranchAuditCategory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum BranchAuditCategory
{
    Architecture = 0,

    Contradiction = 1,

    CodeSmell = 2,

    VerificationGap = 3,
}