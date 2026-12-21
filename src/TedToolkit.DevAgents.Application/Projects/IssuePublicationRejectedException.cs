// -----------------------------------------------------------------------
// <copyright file="IssuePublicationRejectedException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Projects;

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