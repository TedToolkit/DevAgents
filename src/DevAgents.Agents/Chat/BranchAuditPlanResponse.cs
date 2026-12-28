// -----------------------------------------------------------------------
// <copyright file="BranchAuditPlanResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

internal sealed class BranchAuditPlanResponse
{
    public string? Action { get; set; }

    public string? Summary { get; set; }

    public IReadOnlyList<BranchAuditCandidateResponse>? Candidates { get; set; }

    public IReadOnlyList<string>? SelectedKeys { get; set; }

    public string? FollowUpQuestion { get; set; }

    public IReadOnlyList<ChatReplyQuestionResponse>? ClarifyingQuestions { get; set; }
}