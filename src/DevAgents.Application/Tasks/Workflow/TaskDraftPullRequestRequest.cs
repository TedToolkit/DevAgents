// -----------------------------------------------------------------------
// <copyright file="TaskDraftPullRequestRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskDraftPullRequestRequest(
    TaskPullRequestIdentity Identity,
    string Title,
    string Body,
    int? ExistingPullRequestNumber = null,
    bool AssignToSelf = true);