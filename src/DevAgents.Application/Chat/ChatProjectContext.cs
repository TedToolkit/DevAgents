// -----------------------------------------------------------------------
// <copyright file="ChatProjectContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Chat;

internal sealed record ChatProjectContext(string Directory, string Destination, string Branch,
    IReadOnlyDictionary<string, string> Guidance, IReadOnlyList<NativeIssue> Issues, string AuthorityDigest, string? TargetRevision = null,
    NativeIssueDiscussion? Discussion = null, ProjectSetupObservation? Setup = null);