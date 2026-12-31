// -----------------------------------------------------------------------
// <copyright file="BulkActionEligibilityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Tests;

internal sealed class BulkActionEligibilityTests
{
    private static readonly RepositoryIdentity _first = new(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 1);

    private static readonly RepositoryIdentity _second = _first with { RepositoryId = 2, };

    [Test]
    [Arguments("TaskStartOrQueue", "1")]
    [Arguments("TaskPause", "2,3")]
    [Arguments("TaskValidate", "1,2,3")]
    [Arguments("TaskCancel", "1,2,3")]
    public async Task TaskActionsRespectIndividualWorkflowStatesAsync(string operation, string eligible)
    {
        var previews = Preview(
            new("Task", _first, 1, TaskStatus: TaskDisplayStatus.Backlog),
            new("Task", _first, 2, TaskStatus: TaskDisplayStatus.Running),
            new("Task", _first, 3, TaskStatus: TaskDisplayStatus.Queued),
            new("Task", _first, 4, TaskStatus: TaskDisplayStatus.Done));

        await Assert.That(previews.Select(p => p.Operation).ToArray())
            .IsEquivalentTo(["TaskStartOrQueue", "TaskPause", "TaskValidate", "TaskCancel",]);
        await AssertDecisionsAsync(previews.Single(p => p.Operation == operation), 4, eligible).ConfigureAwait(false);
    }

    [Test]
    public async Task StartRejectsUnconfirmedDefinitionsAndCancelledPrerequisitesAsync()
    {
        var ready = new Target("Task", _first, 1, TaskStatus: TaskDisplayStatus.Backlog);
        var previews = Preview(ready, ready with { Number = 2, HasConfirmationItems = true, },
            ready with { Number = 3, HasCancelledPrerequisites = true, });

        await Assert.That(previews.Any(p => p.Operation == "TaskStartOrQueue")).IsTrue();
        await AssertDecisionsAsync(previews.Single(p => p.Operation == "TaskStartOrQueue"), 3, "1").ConfigureAwait(false);
    }

    [Test]
    [Arguments("ReviewStart", "1,4")]
    [Arguments("ReviewPause", "2,3")]
    [Arguments("ReviewSyncSnapshot", "1,4")]
    [Arguments("ReviewCancel", "2,3,4")]
    public async Task ReviewActionsDistinguishActiveIdleAndPausedReviewsAsync(string operation, string eligible)
    {
        var previews = Preview(
            new("Review", _first, 1, ReviewStatus: ReviewExecutionStatus.Idle),
            new("Review", _first, 2, ReviewStatus: ReviewExecutionStatus.Running),
            new("Review", _first, 3, ReviewStatus: ReviewExecutionStatus.Queued),
            new("Review", _first, 4, ReviewStatus: ReviewExecutionStatus.Paused));

        await Assert.That(previews.Select(p => p.Operation).ToArray())
            .IsEquivalentTo(["ReviewStart", "ReviewPause", "ReviewSyncSnapshot", "ReviewCancel",]);
        await AssertDecisionsAsync(previews.Single(p => p.Operation == operation), 4, eligible).ConfigureAwait(false);
    }

    [Test]
    [Arguments("IssuePrepareOnly")]
    [Arguments("IssuePrepareAndQueue")]
    public async Task PreparationRetainsOwningProjectAndEffectiveBranchAsync(string operation)
    {
        var issue = new Target("Issue", _first, 7, DefaultBranch: "main");
        var previews = Preview(issue, issue with { TargetBranch = "main", },
            issue with { Project = _second, }, issue with { Number = 8, TargetBranch = "release", },
            issue with { Number = 9, });

        await Assert.That(previews.Select(p => p.Operation).ToArray())
            .IsEquivalentTo(["IssuePrepareOnly", "IssuePrepareAndQueue",]);
        var preview = previews.Single(p => p.Operation == operation);
        await Assert.That(preview.SelectedCount).IsEqualTo(4);
        await Assert.That(preview.EligibleCount).IsEqualTo(4);
        await Assert.That(preview.IneligibleCount).IsEqualTo(0);
        await Assert.That(preview.IsEnabled).IsTrue();
        (RepositoryIdentity Project, int Number, string? EffectiveTargetBranch)[] expected =
            [(_first, 7, "main"), (_second, 7, "main"), (_first, 8, "release"), (_first, 9, "main"),];
        await Assert.That(preview.Items.Where(i => i.IsEligible)
            .Select(i => (i.Project, i.Number, i.EffectiveTargetBranch)).ToArray())
            .IsEquivalentTo(expected);
    }

    [Test]
    [Arguments("Task", "TaskPause")]
    [Arguments("Review", "ReviewPause")]
    public async Task PauseWithoutActiveTargetsExplainsWhyDispatchIsDisabledAsync(string kind, string operation)
    {
        var inactive = kind == "Task"
            ? new Target(kind, _first, 7, TaskStatus: TaskDisplayStatus.Backlog)
            : new Target(kind, _first, 7, ReviewStatus: ReviewExecutionStatus.Idle);
        var previews = Preview(inactive, inactive with { }, inactive with { Project = _second, });
        await Assert.That(previews.Any(p => p.Operation == operation)).IsTrue();
        var pause = previews.Single(p => p.Operation == operation);
        await AssertDecisionsAsync(pause, 2, "").ConfigureAwait(false);
        await Assert.That(string.IsNullOrWhiteSpace(pause.DisabledReason)).IsFalse();
        await Assert.That(pause.Items.Select(i => i.Project).ToArray()).IsEquivalentTo([_first, _second,]);
    }

    private static async Task AssertDecisionsAsync(OperationPreview preview, int selected, string eligible)
    {
        var count = eligible.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        await Assert.That(preview.SelectedCount).IsEqualTo(selected);
        await Assert.That(preview.EligibleCount).IsEqualTo(count);
        await Assert.That(preview.IneligibleCount).IsEqualTo(selected - count);
        await Assert.That(preview.IsEnabled).IsEqualTo(count > 0);
        await Assert.That(preview.Items.Length).IsEqualTo(selected);
        await Assert.That(preview.Items.Select(i => (i.Project, i.Number)).Distinct().Count()).IsEqualTo(selected);
        await Assert.That(string.Join(",", preview.Items.Where(i => i.IsEligible).Select(i => i.Number).Order()))
            .IsEqualTo(eligible);
        await Assert.That(preview.Items.All(i => i.IsEligible || !string.IsNullOrWhiteSpace(i.Reason))).IsTrue();
        if (preview.Operation is not ("TaskCancel" or "ReviewCancel"))
        {
            return;
        }

        await Assert.That(preview.RequiresConfirmation).IsTrue();
    }

    private static OperationPreview[] Preview(params Target[] targets)
    {
        // Late-bind the preview contract so missing operations fail the behavioral assertions.
        var contract = typeof(RepositoryIdentity).Assembly.GetType("DevAgents.Application.Contracts.Services.IBulkActionService");
        var service = typeof(TaskPreparationService).Assembly.GetType("DevAgents.Application.BulkActions.BulkActionService");
        if (contract?.GetMethod("Preview") is not { } preview || service is null || !contract.IsAssignableFrom(service))
        {
            return Array.Empty<OperationPreview>();
        }

        var input = JsonSerializer.SerializeToElement(targets, _jsonOptions)
            .Deserialize(preview.GetParameters().Single().ParameterType, _jsonOptions);
        var result = preview.Invoke(Activator.CreateInstance(service), [input,]);
        return JsonSerializer.SerializeToElement(result, _jsonOptions).Deserialize<OperationPreview[]>(_jsonOptions)
            ?? Array.Empty<OperationPreview>();
    }

    private static readonly JsonSerializerOptions _jsonOptions = new() { Converters = { new JsonStringEnumConverter(), }, };

    private sealed record Target(string Kind, RepositoryIdentity Project, int Number,
        TaskDisplayStatus? TaskStatus = null, ReviewExecutionStatus? ReviewStatus = null,
        string? DefaultBranch = null, string? TargetBranch = null,
        bool HasConfirmationItems = false, bool HasCancelledPrerequisites = false);

    private readonly record struct OperationPreview(string Operation, int SelectedCount, int EligibleCount,
        int IneligibleCount, bool IsEnabled, bool RequiresConfirmation, string? DisabledReason, Decision[] Items);

    private readonly record struct Decision(RepositoryIdentity Project, int Number, bool IsEligible, string? Reason,
        string? EffectiveTargetBranch);
}