// -----------------------------------------------------------------------
// <copyright file="GitCheckout.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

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

    public bool Equals(GitCheckout? other)
    {
        return other is not null && RelativePath == other.RelativePath && Diagnostic == other.Diagnostic
            && HasOtherRemotes == other.HasOtherRemotes && Remotes.SequenceEqual(other.Remotes);
    }

    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(RelativePath);
        hash.Add(Diagnostic);
        hash.Add(HasOtherRemotes);
        foreach (var remote in Remotes)
        {
            hash.Add(remote);
        }

        return hash.ToHashCode();
    }
}