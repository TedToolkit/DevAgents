// -----------------------------------------------------------------------
// <copyright file="ObservedIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ObservedIssue(NativeIssue Issue, string Revision, bool IsCandidate)
{
    [JsonIgnore]
    public TaskIssueSelection Reference
    {
        get
        {
            return new(Issue.Id, Revision);
        }
    }
}