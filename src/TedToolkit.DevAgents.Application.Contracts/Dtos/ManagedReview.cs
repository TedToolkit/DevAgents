// -----------------------------------------------------------------------
// <copyright file="ManagedReview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ManagedReview(int Id, long NativeId, int NativeNumber, Uri NativeUrl, IReadOnlyList<string> CandidateRevisions)
{
    [JsonIgnore]
    public string CurrentCandidateRevision
    {
        get
        {
            return CandidateRevisions[^1];
        }
    }

    [JsonIgnore]
    public string Reference
    {
        get
        {
            return new ProjectObjectReference(ProjectObjectKind.Review, Id).ToString();
        }
    }
}