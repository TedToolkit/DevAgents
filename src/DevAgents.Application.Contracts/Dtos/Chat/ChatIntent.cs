// -----------------------------------------------------------------------
// <copyright file="ChatIntent.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ChatIntent
{
    Discuss = 0,

    PrepareIssue = 1,

    ReviseProposal = 2,

    ClarifyPreparation = 3,

    ReviseTask = 4,

    AnalyzeIssueDefinition = 5,
}