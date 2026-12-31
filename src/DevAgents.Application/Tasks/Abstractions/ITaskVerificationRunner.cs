// -----------------------------------------------------------------------
// <copyright file="ITaskVerificationRunner.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public interface ITaskVerificationRunner
{
    /// <summary>Runners that do not require a repository script can proceed directly to Red.</summary>
    TaskVerificationOutcome? CheckRedSetup(TaskVerificationRequest request)
    {
        return null;
    }

    Task<TaskVerificationOutcome> VerifyAsync(TaskVerificationRequest request, CancellationToken cancellationToken);
}