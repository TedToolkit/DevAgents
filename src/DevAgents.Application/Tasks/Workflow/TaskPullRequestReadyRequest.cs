// -----------------------------------------------------------------------
// <copyright file="TaskPullRequestReadyRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskPullRequestReadyRequest(
    TaskPullRequestIdentity Identity,
    int PullRequestNumber,
    string Title,
    string Body,
    bool AssignToSelf = true);