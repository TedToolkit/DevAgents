// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowVerificationExecutor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed class TaskWorkflowVerificationExecutor(
    ITaskVerificationRunner verifier,
    TaskWorkflowStateStore stateStore,
    Action<Guid, RepositoryIdentity, int, string?, string?> raiseStateChanged)
{
    public async Task<(TaskWorkflowRevision Workflow, TaskVerificationOutcome Outcome)> ExecuteAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskWorkflowRevision workflow,
        TaskVerificationRequest request,
        CancellationToken cancellationToken)
    {
        var verificationStage = workflow.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Verification)
            ?? throw new WorkflowAttemptException($"Task {taskId}, workflow {workflow.Revision} has no verification stage.");
        var verificationStageAttempt = await stateStore.BeginAttemptAsync(
            projectStateId, project, checkout, taskId, workflow, verificationStage,
            TaskWorkflowActor.Harness, request.CandidateCommitSha, "Running deterministic verification.", null, cancellationToken)
            .ConfigureAwait(false);
        raiseStateChanged(projectStateId, project, taskId, verificationStage.Title, "Verifying candidate...");

        var outcome = await verifier.VerifyAsync(request, cancellationToken).ConfigureAwait(false);
        var state = outcome.Passed ? TaskWorkflowAttemptState.Passed : TaskWorkflowAttemptState.Failed;
        var summary = outcome.Passed ? outcome.Summary : (outcome.FailureDigest ?? outcome.Summary);
        workflow = await stateStore.CompleteAndAdvanceAsync(
            verificationStageAttempt, checkout,
            state, summary,
            [new(TaskWorkflowEvidenceKind.Verified, outcome.Summary, outcome.ArtifactReference, request.CandidateCommitSha),],
            null, request.CandidateCommitSha, cancellationToken).ConfigureAwait(false);
        return (workflow, outcome);
    }
}