// -----------------------------------------------------------------------
// <copyright file="IssueWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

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

        return await RunAuthoringAsync(
            string.IsNullOrWhiteSpace(workingDirectory) ? project.Directory : workingDirectory,
            prompt, IssueAuthoringSchemas.CreateInteractiveSchema(), roleAssignment, resumeSession, diagnosticContext,
            response => IssueAuthoringParser.ParseInteractiveTurn(response
                ?? throw new InvalidDataException("Issue authoring requires a complete structured result.")),
            cancellationToken).ConfigureAwait(false);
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

        return await RunAuthoringAsync(
            string.IsNullOrWhiteSpace(workingDirectory) ? project.Directory : workingDirectory,
            prompt, IssueAuthoringSchemas.CreateBatchDraftsSchema(), roleAssignment, resumeSession, diagnosticContext,
            response => IssueAuthoringParser.ParseBatchDrafts(response
                ?? throw new InvalidOperationException("The runtime did not return complete Issue drafts.")),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<(T Result, AgentRunResult Run)> RunAuthoringAsync<T>(
        string directory, string prompt, JsonElement schema, AgentRoleAssignment? roleAssignment,
        (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) session,
        AgentDiagnosticContext? diagnosticContext, Func<string?, T> parse, CancellationToken cancellationToken)
    {
        var run = await agents.AnalyzeChatAsync(directory, prompt, schema, roleAssignment, session, cancellationToken,
            diagnosticContext).ConfigureAwait(false);
        try
        {
            return (parse(run.GetCompleteResponse()), run);
        }
        catch
        {
            var previous = AgentSessionRef.TryCreate(session.Runtime, session.SessionId, directory, session.ProfileDirectory);
            if (AgentSessionRef.TryCreate(run, directory) is { } created && created != previous)
            {
                await agents.ArchiveSessionsAsync([created,], CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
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