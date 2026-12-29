// -----------------------------------------------------------------------
// <copyright file="IssueWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Chat;
using DevAgents.Application.Agents;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Issues;

[Singleton]
internal sealed class IssueWorkflow(IAgentExecutionGateway agents)
{
    internal async Task<(ParsedIssueAuthoringTurn Turn, AgentRunResult Run)> ClarifyOrAuthorAsync(
        ChatProjectContext project,
        RepositoryPlatform platform,
        string evidenceText,
        string referencesText,
        string historyJson,
        string objective,
        string? priorDraftText,
        ResolvedOutputLanguage? outputLanguage,
        bool allowClarification,
        AgentRoleAssignment? roleAssignment,
        (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) resumeSession,
        string? workingDirectory,
        AgentDiagnosticContext? diagnosticContext,
        CancellationToken cancellationToken,
        string? inlinedTemplatesText = null,
        IReadOnlyList<string>? availableLabels = null,
        IReadOnlyList<string>? availableMilestones = null,
        string? sourceContextReference = null)
    {
        var shortSha = !string.IsNullOrWhiteSpace(project.TargetRevision) && project.TargetRevision.Length > 7
            ? project.TargetRevision[..7]
            : project.TargetRevision;
        var openIssuesText = FormatOpenIssues(project.Issues);
        var prompt = IssueAuthoringPromptBuilder.BuildInteractiveAuthorPrompt(
            platform,
            project.Destination,
            project.Branch,
            shortSha,
            evidenceText,
            referencesText,
            openIssuesText,
            historyJson,
            objective,
            priorDraftText,
            outputLanguage,
            allowClarification,
            inlinedTemplatesText,
            availableLabels,
            availableMilestones,
            sourceContextReference);

        var effectiveDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? project.Directory : workingDirectory;
        var run = await agents.AnalyzeAsync(
                effectiveDirectory,
                prompt,
                null,
                IssueAuthoringSchemas.CreateInteractiveSchema(),
                null,
                cancellationToken,
                usesInteractiveSlot: true,
                roleAssignment: roleAssignment,
                resumeSessionId: resumeSession.SessionId,
                resumeSessionRuntime: resumeSession.Runtime,
                resumeSessionProfileDirectory: resumeSession.ProfileDirectory,
                diagnosticContext: diagnosticContext,
                keepSessionForChat: true)
            .ConfigureAwait(false);
        if (run.GetCompleteResponse() is not { } response)
        {
            await ArchiveNewSessionAsync(run, effectiveDirectory, resumeSession).ConfigureAwait(false);
            throw new InvalidDataException("Issue authoring requires a complete structured result.");
        }

        try
        {
            var turn = IssueAuthoringParser.ParseInteractiveTurn(response);
            return (turn, run);
        }
        catch (Exception)
        {
            await ArchiveNewSessionAsync(run, effectiveDirectory, resumeSession).ConfigureAwait(false);
            throw;
        }
    }

    internal async Task<(IReadOnlyList<ParsedIssueDraft> Drafts, AgentRunResult Run)> DraftBatchAsync(
        ChatProjectContext project,
        RepositoryPlatform platform,
        string branch,
        string shortSha,
        string evidenceText,
        string openIssuesText,
        IReadOnlyList<BranchAuditCandidate> selectedCandidates,
        string historyJson,
        ResolvedOutputLanguage? outputLanguage,
        AgentRoleAssignment? roleAssignment,
        (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) resumeSession,
        string? workingDirectory,
        AgentDiagnosticContext? diagnosticContext,
        CancellationToken cancellationToken,
        string? inlinedTemplatesText = null,
        IReadOnlyList<string>? availableLabels = null,
        string? designGuidance = null,
        IReadOnlyList<string>? availableMilestones = null)
    {
        var prompt = IssueAuthoringPromptBuilder.BuildBatchDraftsPrompt(
            platform,
            project.Destination,
            branch,
            shortSha,
            evidenceText,
            openIssuesText,
            selectedCandidates,
            historyJson,
            outputLanguage,
            inlinedTemplatesText,
            availableLabels,
            designGuidance,
            availableMilestones);

        var effectiveDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? project.Directory : workingDirectory;
        var run = await agents.AnalyzeAsync(
                effectiveDirectory,
                prompt,
                null,
                IssueAuthoringSchemas.CreateBatchDraftsSchema(),
                null,
                cancellationToken,
                usesInteractiveSlot: true,
                roleAssignment: roleAssignment,
                resumeSessionId: resumeSession.SessionId,
                resumeSessionRuntime: resumeSession.Runtime,
                resumeSessionProfileDirectory: resumeSession.ProfileDirectory,
                diagnosticContext: diagnosticContext,
                keepSessionForChat: true)
            .ConfigureAwait(false);

        if (run.GetCompleteResponse() is not { } response)
        {
            await ArchiveNewSessionAsync(run, effectiveDirectory, resumeSession).ConfigureAwait(false);
            throw new InvalidOperationException("The runtime did not return complete Issue drafts.");
        }

        try
        {
            var drafts = IssueAuthoringParser.ParseBatchDrafts(response);
            return (drafts, run);
        }
        catch (Exception)
        {
            await ArchiveNewSessionAsync(run, effectiveDirectory, resumeSession).ConfigureAwait(false);
            throw;
        }
    }

    private Task ArchiveNewSessionAsync(
        AgentRunResult run, string directory, (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) previous)
    {
        var persisted = AgentSessionRef.TryCreate(previous.Runtime, previous.SessionId, directory, previous.ProfileDirectory);
        return persisted == AgentSessionRef.TryCreate(run, directory)
            ? Task.CompletedTask
            : agents.ArchiveSessionAsync(run, directory, CancellationToken.None);
    }

    private static string FormatOpenIssues(IReadOnlyList<NativeIssue> issues)
    {
        var openIssues = issues.Where(item => item.IsOpen).ToArray();
        return openIssues.Length == 0
            ? "None."
            : string.Join('\n', openIssues.Select(item =>
                FormattableString.Invariant($"#{item.Number} ({item.State}): {item.Title}")));
    }
}