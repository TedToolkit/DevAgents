// -----------------------------------------------------------------------
// <copyright file="PreparationCheck.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum PreparationCheck
{
    SourceAuthority = 0,

    TargetContext = 1,

    Coverage = 2,

    UniqueIdentityAndIntent = 3,

    PrerequisiteGraph = 4,

    AtomicAdmission = 5,

    StructuredPlannerResult = 6,

    ExistingCoverage = 7,

    AtomicPreparation = 8,
}