// -----------------------------------------------------------------------
// <copyright file="WorkflowAttemptException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

internal sealed class WorkflowAttemptException : InvalidOperationException
{
    public WorkflowAttemptException()
    {
    }

    public WorkflowAttemptException(string message)
        : base(message)
    {
    }

    public WorkflowAttemptException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public bool OwnerCancelled { get; init; }
}