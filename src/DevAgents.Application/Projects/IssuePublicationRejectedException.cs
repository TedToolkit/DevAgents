// -----------------------------------------------------------------------
// <copyright file="IssuePublicationRejectedException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

public sealed class IssuePublicationRejectedException : InvalidOperationException
{
    public IssuePublicationRejectedException()
    {
    }

    public IssuePublicationRejectedException(string message)
        : base(message)
    {
    }

    public IssuePublicationRejectedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}