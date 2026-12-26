// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowSliceExecutor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Agents;
using DevAgents.Agents.Planning;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Tasks;

internal sealed class TaskWorkflowSliceExecutor(
    WorkspaceService workspace,
    IAgentExecutionGateway agents,
    ITaskWorktreeManager worktrees,
    ITaskVerificationRunner verifier,
    TaskWorkflowStateStore stateStore,
    TimeProvider time,
    TimeSpan stallTimeout,
    Func<Guid, RepositoryIdentity, int, string, SynchronousProgress<AgentRunEvent>> createProgress,
    Action<Guid, RepositoryIdentity, int, string?, string?> raiseStateChanged)
{
    public async Task<(TaskWorkflowRevision Workflow, bool Succeeded, string Summary)> ExecuteCodeTddSliceAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string baseCommitSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskImplementationSlice slice,
        IReadOnlyList<string> targetFiles,
        ProjectSetupObservation? setup,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<string> passedSummaries,
        string? failureDigest,
        CancellationToken cancellationToken)
    {
        var redStage = slice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Test);
        var greenStage = slice.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Implementation);
        string? redSessionId = null;
        string? redSummary = null;

        if (redStage is not null && !TaskWorkflowStateStore.IsStagePassed(redStage))
        {
            var redPrompt = CodeSlicePromptBuilder.BuildRed(
                task.Current, slice, targetFiles, contextMap, outputLanguage, passedSummaries, failureDigest);
            var redPermit = new DispatchPermit(
                workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
                worktreePath,
                AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeTests,
                readOnlyFrame: false,
                time.GetUtcNow());

            var redStartedAt = time.GetUtcNow();
            var redRole = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.TestEngineer)
                ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
            var (redRuntime, redModel, redEffort) = WorkspaceService.PreviewExecutor(redRole);

            workflow = await stateStore.AppendAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                new TaskWorkflowAttempt(
                    redStage.Attempts.Count + 1,
                    TaskWorkflowAttemptState.Running,
                    TaskWorkflowActor.Agent,
                    redStartedAt,
                    null,
                    baseCommitSha,
                    $"Writing Red tests for {slice.Title}.",
                    [],
                    redRuntime,
                    redModel,
                    null,
                    null,
                    redEffort),
                cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, redStage.Title, "Writing failing tests...");

            var redResult = await agents.ExecuteStageAsync(
                redPermit, redPrompt, null, null, null,
                redRole,
                cancellationToken, stallTimeout: stallTimeout).ConfigureAwait(false);
            if (redResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (redResult.Status != AgentRunStatus.Completed)
            {
                var err = redResult.Diagnostic ?? $"Red test authoring ended with {redResult.Status}.";
                workflow = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                    TaskWorkflowAttemptState.Failed, err, [], redResult, baseCommitSha, cancellationToken)
                    .ConfigureAwait(false);
                return (workflow, false, err);
            }

            var redVerify = await verifier.VerifyAsync(
                new TaskVerificationRequest(
                    projectStateId, worktreePath, baseCommitSha, baseCommitSha, TaskWorkflowProfile.CodeTdd,
                    targetFiles, setup?.Configuration.VerificationScript, setup?.VerificationScriptBlobSha,
                    RunScript: !string.IsNullOrWhiteSpace(setup?.Configuration.VerificationScript),
                    ExpectBehavioralFailure: true),
                cancellationToken).ConfigureAwait(false);
            if (!redVerify.Passed)
            {
                workflow = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                    TaskWorkflowAttemptState.Failed, redVerify.FailureDigest ?? redVerify.Summary,
                    [new(TaskWorkflowEvidenceKind.Verified, redVerify.Summary, redVerify.ArtifactReference, baseCommitSha),],
                    redResult, baseCommitSha, cancellationToken).ConfigureAwait(false);
                return (workflow, false, redVerify.FailureDigest ?? redVerify.Summary);
            }

            var redFallback = string.Create(CultureInfo.InvariantCulture, $"test(task-&{task.Id}): {slice.Title}");
            var redElapsed = (time.GetUtcNow() - redStartedAt).TotalSeconds;
            var (redCommitMessage, redCleanSummary) = TaskGitCommitFormatter.FormatCommit(
                redResult.FinalResponse, redFallback, redStage.Title, redStage.Attempts.Count,
                AgentRole.TestEngineer, redResult, redElapsed);
            var redIdentity = TaskGitCommitFormatter.CreateIdentity(AgentRole.TestEngineer, redResult);
            var redCommit = await worktrees.CommitCheckpointAsync(
                worktreePath,
                redCommitMessage,
                null,
                documentationOnly: false,
                cancellationToken,
                redIdentity).ConfigureAwait(false);
            if (redCommit.FrameViolation is not null)
            {
                workflow = await stateStore.CompleteAttemptAsync(
                    projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                    TaskWorkflowAttemptState.Failed, redCommit.FrameViolation, [], redResult, baseCommitSha, cancellationToken)
                    .ConfigureAwait(false);
                return (workflow, false, redCommit.FrameViolation);
            }

            redSessionId = redResult.SessionId;
            redSummary = string.IsNullOrWhiteSpace(redCleanSummary) ? redVerify.Summary : redCleanSummary;
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, redStage.Id,
                TaskWorkflowAttemptState.Passed, redSummary,
                [new(TaskWorkflowEvidenceKind.Verified, redVerify.Summary, redCommit.CommitSha, redCommit.CommitSha),],
                redResult, redCommit.CommitSha, cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, redStage.Title, redSummary);
        }
        else if (redStage is { Attempts.Count: > 0, })
        {
            redSessionId = redStage.Attempts[^1].SessionId;
            redSummary = redStage.Attempts[^1].Summary;
        }

        if (greenStage is null || TaskWorkflowStateStore.IsStagePassed(greenStage))
        {
            var existingGreenSummary = greenStage is { Attempts.Count: > 0, } ? greenStage.Attempts[^1].Summary : null;
            return (workflow, true, existingGreenSummary ?? redSummary ?? "Completed.");
        }

        var greenPrompt = CodeSlicePromptBuilder.BuildGreen(
            task.Current, slice, targetFiles, contextMap, outputLanguage, redSummary, failureDigest);
        var greenPermit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath,
            AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeCode
                | AgentEffect.WriteWorktreeTests,
            readOnlyFrame: false,
            time.GetUtcNow());

        var greenRole = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        var (greenRuntime, greenModel, greenEffort) = WorkspaceService.PreviewExecutor(greenRole);
        var greenStartedAt = time.GetUtcNow();
        workflow = await stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
            new TaskWorkflowAttempt(
                greenStage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                greenStartedAt,
                null,
                baseCommitSha,
                $"Implementing Green code for {slice.Title}.",
                [],
                greenRuntime,
                greenModel,
                null,
                null,
                greenEffort),
            cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, greenStage.Title, "Implementing code...");

        var greenResult = await agents.ExecuteStageAsync(
            greenPermit, greenPrompt, null, null, null,
            greenRole,
            cancellationToken, resumeSessionId: redSessionId, stallTimeout: stallTimeout)
            .ConfigureAwait(false);
        if (greenResult.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (greenResult.Status != AgentRunStatus.Completed)
        {
            var err = greenResult.Diagnostic ?? $"Green implementation ended with {greenResult.Status}.";
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
                TaskWorkflowAttemptState.Failed, err, [], greenResult, baseCommitSha, cancellationToken).ConfigureAwait(false);
            return (workflow, false, err);
        }

        var greenVerify = await verifier.VerifyAsync(
            new TaskVerificationRequest(
                projectStateId, worktreePath, baseCommitSha, baseCommitSha, TaskWorkflowProfile.CodeTdd,
                targetFiles, setup?.Configuration.VerificationScript, setup?.VerificationScriptBlobSha,
                RunScript: !string.IsNullOrWhiteSpace(setup?.Configuration.VerificationScript)),
            cancellationToken).ConfigureAwait(false);
        if (!greenVerify.Passed)
        {
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
                TaskWorkflowAttemptState.Failed, greenVerify.FailureDigest ?? greenVerify.Summary,
                [new(TaskWorkflowEvidenceKind.Verified, greenVerify.Summary, greenVerify.ArtifactReference, baseCommitSha),],
                greenResult, baseCommitSha, cancellationToken).ConfigureAwait(false);
            return (workflow, false, greenVerify.FailureDigest ?? greenVerify.Summary);
        }

        var greenFallback = string.Create(CultureInfo.InvariantCulture, $"feat(task-&{task.Id}): {slice.Title}");
        var greenElapsed = (time.GetUtcNow() - greenStartedAt).TotalSeconds;
        var (greenCommitMessage, greenCleanSummary) = TaskGitCommitFormatter.FormatCommit(
            greenResult.FinalResponse, greenFallback, greenStage.Title, greenStage.Attempts.Count,
            AgentRole.Developer, greenResult, greenElapsed);
        var greenIdentity = TaskGitCommitFormatter.CreateIdentity(AgentRole.Developer, greenResult);
        var greenCommit = await worktrees.CommitCheckpointAsync(
            worktreePath,
            greenCommitMessage,
            null,
            documentationOnly: false,
            cancellationToken,
            greenIdentity).ConfigureAwait(false);
        if (greenCommit.FrameViolation is not null)
        {
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
                TaskWorkflowAttemptState.Failed, greenCommit.FrameViolation, [], greenResult, baseCommitSha, cancellationToken)
                .ConfigureAwait(false);
            return (workflow, false, greenCommit.FrameViolation);
        }

        var greenSummary = string.IsNullOrWhiteSpace(greenCleanSummary) ? greenVerify.Summary : greenCleanSummary;
        workflow = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, greenStage.Id,
            TaskWorkflowAttemptState.Passed, greenSummary,
            [new(TaskWorkflowEvidenceKind.Verified, greenVerify.Summary, greenCommit.CommitSha, greenCommit.CommitSha),],
            greenResult, greenCommit.CommitSha, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, greenStage.Title, greenSummary);
        return (workflow, true, greenSummary);
    }

    public async Task<(TaskWorkflowRevision Workflow, bool Succeeded, string Summary)> ExecuteInvestigationSliceAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string baseCommitSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskImplementationSlice slice,
        TaskWorkflowStage stage,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? failureDigest,
        string? resumeSessionId,
        CancellationToken cancellationToken)
    {
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        var (expectedRuntime, expectedModel, expectedEffort) = WorkspaceService.PreviewExecutor(roleAssignment);
        workflow = await stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                time.GetUtcNow(),
                null,
                baseCommitSha,
                $"Investigating {slice.Title}.",
                [],
                expectedRuntime,
                expectedModel,
                null,
                null,
                expectedEffort),
            cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, stage.Title, "Investigating...");

        var prompt = InvestigationPromptBuilder.Build(task.Current, contextMap, outputLanguage, failureDigest);
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath, AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode, readOnlyFrame: true,
            time.GetUtcNow());

        var result = await agents.ExecuteStageAsync(
            permit, prompt, null, null, null,
            roleAssignment,
            cancellationToken, resumeSessionId: resumeSessionId, stallTimeout: stallTimeout,
            archiveSessionAfterCompletion: false).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            var err = result.Diagnostic ?? $"Investigation ended with {result.Status}.";
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
                TaskWorkflowAttemptState.Failed, err, [], result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            return (workflow, false, err);
        }

        var summary = result.FinalResponse.Trim();
        workflow = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Assessed, "Investigation findings recorded.", result.RunId ?? result.SessionId, baseCommitSha),],
            result, baseCommitSha, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, stage.Title, "Investigation complete.");
        return (workflow, true, summary);
    }

    public async Task<(TaskWorkflowRevision Workflow, bool Succeeded, string Summary)> ExecuteDocumentationSliceAsync(
        Guid workspaceId,
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        string worktreePath,
        string baseCommitSha,
        PreparedTask task,
        TaskWorkflowRevision workflow,
        TaskImplementationSlice slice,
        TaskWorkflowStage stage,
        IReadOnlyList<string> targetFiles,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        IReadOnlyList<string> passedSummaries,
        string? failureDigest,
        string? wipPatchSummary,
        string wipPatchPath,
        TaskWorkflowProfile profile,
        string? resumeSessionId,
        CancellationToken cancellationToken)
    {
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Developer);
        var (expectedRuntime, expectedModel, expectedEffort) = WorkspaceService.PreviewExecutor(roleAssignment);
        var startedAt = time.GetUtcNow();
        workflow = await stateStore.AppendAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            new TaskWorkflowAttempt(
                stage.Attempts.Count + 1,
                TaskWorkflowAttemptState.Running,
                TaskWorkflowActor.Agent,
                startedAt,
                null,
                baseCommitSha,
                $"Executing {slice.Title}.",
                [],
                expectedRuntime,
                expectedModel,
                null,
                null,
                expectedEffort),
            cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, stage.Title, $"Working on {slice.Title}...");

        var prompt = DocumentationSlicePromptBuilder.Build(
            task.Current, slice, targetFiles, contextMap, outputLanguage, passedSummaries, failureDigest, wipPatchSummary);
        var docEffects = profile == TaskWorkflowProfile.Documentation
            ? AgentEffect.ReadRepositoryRevision | AgentEffect.WriteWorktreeCode
            : AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode | AgentEffect.WriteWorktreeCode;
        var permit = new DispatchPermit(
            workspaceId, projectStateId, project, task.Id, task.Current.Revision, task.Current.TargetBranch,
            worktreePath,
            docEffects,
            readOnlyFrame: false,
            time.GetUtcNow());

        var progress = createProgress(projectStateId, project, task.Id, stage.Title);

        var result = await agents.ExecuteStageAsync(
            permit, prompt, progress, null, null, roleAssignment, cancellationToken,
            resumeSessionId: resumeSessionId, stallTimeout: stallTimeout,
            archiveSessionAfterCompletion: false).ConfigureAwait(false);

        if (result.Status == AgentRunStatus.Canceled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.Status != AgentRunStatus.Completed)
        {
            var failure = result.Diagnostic ?? $"Slice execution ended with {result.Status}.";
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
                TaskWorkflowAttemptState.Failed, failure,
                [new(TaskWorkflowEvidenceKind.Assessed, failure, result.RunId ?? result.SessionId, baseCommitSha),],
                result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, stage.Title, failure);
            return (workflow, false, failure);
        }

        var docFallback = string.Create(CultureInfo.InvariantCulture, $"docs(task-&{task.Id}): {slice.Title}");
        var docElapsed = (time.GetUtcNow() - startedAt).TotalSeconds;
        var docAttemptNumber = stage.Attempts.Count;
        var (docCommitMessage, docCleanSummary) = TaskGitCommitFormatter.FormatCommit(
            result.FinalResponse, docFallback, stage.Title, docAttemptNumber,
            AgentRole.Developer, result, docElapsed);
        var docIdentity = TaskGitCommitFormatter.CreateIdentity(AgentRole.Developer, result);
        var commit = await worktrees.CommitCheckpointAsync(
            worktreePath,
            docCommitMessage,
            targetFiles,
            documentationOnly: profile == TaskWorkflowProfile.Documentation,
            cancellationToken,
            docIdentity).ConfigureAwait(false);

        if (commit.FrameViolation is not null)
        {
            workflow = await stateStore.CompleteAttemptAsync(
                projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
                TaskWorkflowAttemptState.Failed, commit.FrameViolation,
                [new(TaskWorkflowEvidenceKind.Verified, commit.FrameViolation, $"frame-{task.Id}", baseCommitSha),],
                result, baseCommitSha, cancellationToken).ConfigureAwait(false);
            raiseStateChanged(projectStateId, project, task.Id, stage.Title, commit.FrameViolation);
            return (workflow, false, commit.FrameViolation);
        }

        if (File.Exists(wipPatchPath))
        {
            try
            {
                File.Delete(wipPatchPath);
            }
            catch (IOException)
            {
                // Best-effort cleanup of consumed WIP patch.
            }
        }

        var summary = string.IsNullOrWhiteSpace(docCleanSummary)
            ? $"Updated {commit.ChangedFiles.Count} file(s)."
            : docCleanSummary;
        var artifactRef = commit.HasChanges ? commit.CommitSha : (result.RunId ?? $"no-changes-{baseCommitSha}");
        var checkpointSummary =
            $"Checkpoint {TaskWorkflowDeliveryExecutor.ShortSha(commit.CommitSha)} ({commit.ChangedFiles.Count} file(s)).";
        workflow = await stateStore.CompleteAttemptAsync(
            projectStateId, project, checkout, task.Id, workflow.Revision, stage.Id,
            TaskWorkflowAttemptState.Passed, summary,
            [new(TaskWorkflowEvidenceKind.Verified, checkpointSummary, artifactRef, commit.CommitSha),],
            result, commit.CommitSha, cancellationToken).ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, task.Id, stage.Title, summary);
        return (workflow, true, summary);
    }

    public static async Task<string?> ReadWipSummaryIfExistsAsync(string wipPatchPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(wipPatchPath))
        {
            return null;
        }

        var text = await File.ReadAllTextAsync(wipPatchPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var preview = string.Join('\n', lines.Take(60));
        return lines.Length > 60 ? $"{preview}\n... ({lines.Length - 60} more lines)" : preview;
    }
}