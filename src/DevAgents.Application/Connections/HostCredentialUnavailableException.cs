// -----------------------------------------------------------------------
// <copyright file="HostCredentialUnavailableException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Connections;

public sealed class HostCredentialUnavailableException : InvalidOperationException
{
    public HostCredentialUnavailableException()
        : this("Credential vault unavailable. Allow session-only access or unlock the vault.")
    {
    }

    public HostCredentialUnavailableException(string message)
        : base(message)
    {
    }

    public HostCredentialUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}