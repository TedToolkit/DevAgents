// -----------------------------------------------------------------------
// <copyright file="NativeIssueDiscussion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record NativeIssueDiscussion(TaskIssueSelection Source, IReadOnlyList<NativeIssueComment> Comments,
    string? Digest, string? Diagnostic, NativeAccount? Author = null)
{
    [JsonIgnore]
    public bool IsAvailable
    {
        get
        {
            return Digest is not null && Diagnostic is null;
        }
    }
}