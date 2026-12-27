// -----------------------------------------------------------------------
// <copyright file="TaskRevisionProof.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal static class TaskRevisionProof
{
    internal static string PayloadDigest(TaskRevisionDraft draft)
    {
        var bytes = LegacyTaskState.SerializeDraft(draft with { PayloadDigest = "", });
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static string ContextDigest(TaskWorkspaceContext context, PreparedTask task, TaskBranchContext branch)
    {
        var identity = context.Registration.Identity;
        var canonical = FormattableString.Invariant(
            $"""
            {context.Registration.ProjectStateId:N}
            {identity.Provider}
            {identity.ApiBaseUri.AbsoluteUri}
            {identity.RepositoryId}
            {context.Registration.ConnectionId:N}
            {context.CredentialId:N}
            {context.CredentialFingerprint}
            {task.Id}
            {VerifiedTaskAdmission.DefinitionDigest(task.Current)}
            {branch.Branch}
            {branch.Revision}
            {branch.Setup?.ContextDigest ?? ""}
            """);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    internal static void ValidateAttempt(TaskRevisionDraft draft)
    {
        if (draft.Attempt is { StructuredProposal: { } proposal, Diagnostic: null, } attempt
            && TaskProjectData.ValidAttempt(attempt) && attempt.Clarifications is null
            && (attempt.Runtime == RuntimeKind.Gemini
                || attempt.ToolCalls?.Any(call => call.Server == "passenger" && call.Status == AgentRunStatus.Completed) == true)
            && attempt.Targets is { Count: 1, } targets && targets[0].Branch == draft.Definition.TargetBranch
            && targets[0].Revision == draft.Definition.PlanningRevision
            && (attempt.IssueDefinitions ?? []).ToHashSet().SetEquals(draft.Definition.Sources
                .Where(source => source.Definition is not null).Select(source => source.Definition!))
            && proposal == Encoding.UTF8.GetString(LegacyTaskState.SerializeDefinition(draft.Definition, draft.LegacyTaskIds)))
        {
            return;
        }

        throw new InvalidDataException("A material Task revision has no exact successful Planner attempt.");
    }

    internal static string ReceiptDigest(TaskRevisionReceipt receipt)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(receipt, PlannerJsonContext.Default.TaskRevisionReceipt);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static string ClarificationDigest(PreparationClarification clarification)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(clarification, PlannerJsonContext.Default.PreparationClarification);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}