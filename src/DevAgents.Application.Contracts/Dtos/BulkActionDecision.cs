// -----------------------------------------------------------------------
// <copyright file="BulkActionDecision.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record BulkActionDecision(
    BulkActionTarget Target,
    string? Reason,
    string? EffectiveTargetBranch)
{
    public RepositoryIdentity Project
    {
        get
        {
            return Target.Project;
        }
    }

    public long Number
    {
        get
        {
            return Target.Number;
        }
    }

    public bool IsEligible
    {
        get
        {
            return Reason is null;
        }
    }
}