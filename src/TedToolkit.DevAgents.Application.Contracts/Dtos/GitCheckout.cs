// -----------------------------------------------------------------------
// <copyright file="GitCheckout.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record GitCheckout(string RelativePath, IReadOnlyList<GitRemote> Remotes, string? Diagnostic = null,
    bool HasOtherRemotes = false)
{
    public bool HasConfiguredRemotes
    {
        get
        {
            return Remotes.Count > 0 || HasOtherRemotes;
        }
    }
}