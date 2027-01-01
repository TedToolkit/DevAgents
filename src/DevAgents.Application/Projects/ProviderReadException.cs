// -----------------------------------------------------------------------
// <copyright file="ProviderReadException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

public sealed class ProviderReadException : InvalidOperationException
{
    public ProviderReadException()
    {
    }

    public ProviderReadException(string message)
        : base(message)
    {
    }

    public ProviderReadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ProviderReadException(string message, bool authorityInvalid, bool transient, DateTimeOffset? retryAt = null)
        : base(message)
    {
        AuthorityInvalid = authorityInvalid;
        Transient = transient;
        RetryAt = retryAt;
    }

    public bool AuthorityInvalid { get; }

    public bool Transient { get; }

    public DateTimeOffset? RetryAt { get; }
}