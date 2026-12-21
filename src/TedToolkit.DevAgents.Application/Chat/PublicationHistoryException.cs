// -----------------------------------------------------------------------
// <copyright file="PublicationHistoryException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Chat;

public sealed class PublicationHistoryException : InvalidOperationException
{
    public PublicationHistoryException()
        : this("Restore the owning checkout to reconcile its publication history.")
    {
    }

    public PublicationHistoryException(string message)
        : base(message)
    {
    }

    public PublicationHistoryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}