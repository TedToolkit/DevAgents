// -----------------------------------------------------------------------
// <copyright file="HostCredential.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Connections;

public sealed class HostCredential(string token, bool sessionOnly)
{
    public string Token { get; } = token;

    public bool SessionOnly { get; } = sessionOnly;

    public string? RefreshToken { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? RefreshExpiresAt { get; init; }

    public HostCredential WithSessionOnly(bool value)
    {
        return new(Token, value) { RefreshToken = RefreshToken, ExpiresAt = ExpiresAt, RefreshExpiresAt = RefreshExpiresAt, };
    }
}