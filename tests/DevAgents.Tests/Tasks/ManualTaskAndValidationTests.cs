// -----------------------------------------------------------------------
// <copyright file="ManualTaskAndValidationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class ManualTaskAndValidationTests
{
    [Test]
    public async Task CrossWorkspaceStartUsesOwningApprovalAndOnlyQueuesOnceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var agents = new RuntimeFixture();
        using var runtime = agents.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, agents.CreateWorkflow(runtime), TimeProvider.System);
        var task = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Update guide", "Documentation", "Update guide", "New feature", ["guide.md",], [],
                [new("AC-1", "Guide updated", "Read guide.md", TaskCriterionKind.Outcome),], "main", "Updated guide"),
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.UpdateScopeSettingsAsync(new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(RequireDeliveryApproval: true), CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        for (var i = 0; i < 2; i++)
        {
            await service.ControlInWorkspaceAsync(fixture.Root, stateId, project, task.Id, TaskControlAction.Start, CancellationToken.None)
                .ConfigureAwait(false);
        }

        var data = await store.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var queued = data.Tasks.Single();
        await Assert.That(queued.DeliveryApprovalRequired).IsTrue();
        await Assert.That(queued.ControlHistory!.Single().Action).IsEqualTo(TaskControlAction.Start);
        await Assert.That(queued.QueueOrder).IsNotNull();
    }

    [Test]
    public async Task ManualDraftTaskPersistsShardedRejectsQueueUntilCompleteAndQueuesAfterValidationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var created = await service.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest("Manual draft task", "Development", "", "", [], [], [], "main", ""),
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(created.Id).IsEqualTo(1);
        await Assert.That(created.Current.IsManual).IsTrue();
        await Assert.That(created.Current.ConfirmationItems).IsNotNull();
        await Assert.That(created.Current.ConfirmationItems!.Any(item => item.AffectedArea == "Objective")).IsTrue();

        var editor = new TaskDefinitionEditor(new(fixture.Root, stateId, project, created.Id), created.Current, []);
        await Assert.That(editor.ConfirmationCard).IsNull();
        await Assert.That(editor.HasObjectiveIssues).IsTrue();

        var itemFile = Path.Combine(fixture.Checkout, ".devagents", "tasks", "items", "task-1.json");
        await Assert.That(File.Exists(itemFile)).IsTrue();

        await Assert.That(() => service.QueueAsync(project, created.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();

        await service.EditDefinitionAsync(
            fixture.Root,
            stateId,
            project,
            created.Id,
            created.Current.Revision,
            new TaskDefinitionEdit(
                "Manual complete task",
                "Implement manual feature",
                "Manual feature context",
                ["Update target module",],
                ["Keep existing API stable",],
                [new("AC-1", "Feature works as expected", "Unit test passes", TaskCriterionKind.Outcome),],
                "Updated module and tests",
                ClearConfirmationItems: true,
                TargetBranch: "main"),
            CancellationToken.None).ConfigureAwait(false);

        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var updated = view.Tasks.Single().Task;
        await Assert.That(updated.Current.ConfirmationItems).IsNull();

        await service.QueueAsync(project, created.Id, CancellationToken.None).ConfigureAwait(false);
        var queued = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        await Assert.That(queued.Status).IsEqualTo(PreparedTaskStatus.Ready);
    }

    [Test]
    public async Task AgentRoleAssignmentSelectsExplicitHealthyProviderWithoutGlobalDefaultAsync()
    {
        var baseSnapshot = RuntimeFixture.Available();
        var exhaustedCodex = baseSnapshot with
        {
            Runtime = RuntimeKind.Codex,
            AccountName = "dev@example.com",
            ProfileId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            IsRegistered = true,
            Usage = baseSnapshot.Usage with { State = ObservationState.Current, OrdinaryUsageAllowed = false, },
        };
        var healthyGemini = baseSnapshot with
        {
            Runtime = RuntimeKind.Gemini,
            AccountName = "dev@example.com",
            ProfileId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            IsRegistered = true,
            Usage = baseSnapshot.Usage with { State = ObservationState.Current, OrdinaryUsageAllowed = true, },
            Models =
            [
                new("gemini-2.5-pro", "Gemini 2.5 Pro", ["low", "medium", "high",], "medium", true),
            ],
        };

        var vm = new AgentRoleAssignmentViewModel(AgentRole.Prepare, () => { });
        vm.Load([exhaustedCodex, healthyGemini,], null, null, canInherit: false, isControlEnabled: true);

        await Assert.That(vm.Providers.Count).IsEqualTo(2);
        await Assert.That(vm.Providers[1].ModelOptions[0].Profile.IsExhausted).IsTrue();
        await Assert.That(vm.Providers[1].SelectedModel).IsNull();
        await Assert.That(vm.Providers[0].SelectedModel).IsNotNull();
        await Assert.That(vm.Providers[0].SelectedEffort).IsNotNull();

        var assignment = vm.ToOverride();
        await Assert.That(assignment).IsNotNull();
        await Assert.That(assignment!.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(assignment.ModelId).IsEqualTo("gemini-2.5-pro");
        await Assert.That(assignment.ReasoningEffort).IsEqualTo("medium");
    }

    [Test]
    public async Task FailedPrepareReportsCauseWithoutCreatingDraftTasksAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var source = observation.Issues.Issues.Single();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(RuntimeKind.Gemini, "gemini-2.5-pro", null, "s1", "r1", AgentRunStatus.Failed, true,
                null, [], "Simulated runtime failure"),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var completedTcs = new TaskCompletionSource<PreparationQueueSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.PreparationQueueChanged += (_, args) =>
        {
            if (args.Snapshot.TotalCount != 0 || args.Snapshot.RecentOutcomes is not { Count: > 0, })
            {
                return;
            }

            completedTcs.TrySetResult(args.Snapshot);
        };

        service.EnqueuePreparation(fixture.Root, observation.Registration.ProjectStateId, project,
            observation.Registration.LastKnownFullName, [source.Reference,], false, TaskPreparationGranularity.Auto);

        var snapshot = await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(snapshot.RecentFailureCount).IsEqualTo(1);
        var outcome = snapshot.RecentOutcomes!.Single();
        await Assert.That(outcome.Status).IsEqualTo(PreparationStatus.Failed);
        await Assert.That(outcome.TaskCount).IsEqualTo(0);
        await Assert.That(outcome.Diagnostic).Contains("Simulated runtime failure");
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(0);
        await Assert.That(view.Preparations.Single().Status).IsEqualTo(PreparationStatus.Failed);
    }

    [Test]
    public async Task PartialResponseNeverCreatesAnUnlinkedTaskAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        var source = observation.Issues.Issues.Single();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        const string partialJson = """
            ```json
            {
              "tasks": [
                {
                  "title": "Salvaged partial task title",
                  "objective": "Salvaged objective from partial AI output",
                  "scope": ["src/DevAgents/Program.cs"]
                }
              ]
            }
            ```
            """;
        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(RuntimeKind.Gemini, "gemini-2.5-pro", null, "s1", "r1", AgentRunStatus.Completed, true,
                partialJson, [], "Incomplete output"),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var completedTcs = new TaskCompletionSource<PreparationQueueSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.PreparationQueueChanged += (_, args) =>
        {
            if (args.Snapshot.TotalCount != 0 || args.Snapshot.RecentOutcomes is not { Count: > 0, })
            {
                return;
            }

            completedTcs.TrySetResult(args.Snapshot);
        };

        service.EnqueuePreparation(fixture.Root, observation.Registration.ProjectStateId, project,
            observation.Registration.LastKnownFullName, [source.Reference,], false, TaskPreparationGranularity.Auto);

        await completedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(0);
        await Assert.That(view.Preparations.Single().Diagnostic).Contains("Incomplete output");
    }

    [Test]
    [Arguments(RuntimeKind.Codex)]
    [Arguments(RuntimeKind.Gemini)]
    [Arguments(RuntimeKind.Acp)]
    public async Task CompletedResponseWithoutToolTelemetryPassesPlannerCheckAsync(RuntimeKind kind)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var branch = fixture.Service.State.Projects.Single().Registration.LastKnownDefaultBranch;
        var proposal = new PlannerProposal(
            [new(source.Issue.Id, source.Revision, [new("r1", "Implement Gemini support"),]),],
            [new("task", branch, "Gemini Task", "Support Gemini without tool telemetry", "Context",
                ["src/DevAgents/Program.cs",], ["Keep AOT compatible",],
                [new("c1", "Works as expected", "Unit tests pass"),], branch,
                [new(source.Issue.Id, source.Revision, "r1", ["c1",]),], [], "Working Gemini support"),],
            [],
            [],
            "Single cohesive task");
        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(kind, "test-model", null, "s1", "r1", AgentRunStatus.Completed, false,
                JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal), [], null),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var result = await service.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Prepared);
        await Assert.That(result.TaskIds.Count).IsEqualTo(1);
    }

    [Test]
    public async Task TaskDefinitionEditorAutoClearsDeterministicEmptyWarningsOnSaveAndSupportsPrMergeAndMultiOptionsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var created = await service.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest("Draft task", "Development", "", "Some context", [], [], [], "main", ""),
            CancellationToken.None).ConfigureAwait(false);

        var editor = new TaskDefinitionEditor(
            new TaskSelectionKey(fixture.Root, stateId, project, created.Id),
            created.Current,
            Array.Empty<TaskAcceptanceItem>());
        await Assert.That(editor.HasOverviewIssues).IsTrue();
        await Assert.That(editor.HasImplementationIssues).IsTrue();
        await Assert.That(editor.HasAcceptanceCriteriaIssues).IsTrue();

        editor.ApplySuggestion(nameof(TaskDefinition.Objective), new TaskFieldSuggestionOption(
            "Concise goal",
            "Clear measurable objective",
            SuggestedText: "Implement feature completely"));
        editor.Scope.Add(new("src/Program.cs"));
        editor.Deliverable = "Updated feature";
        editor.Criteria.Add(new(
            new("AC-1", "Feature works", "Tests pass", TaskCriterionKind.Outcome),
            Array.Empty<TaskAcceptanceSourceItem>()));
        editor.DeliveryMode = TaskDeliveryMode.PullRequestMerge;
        await Assert.That(editor.EffectiveDeliveryModeIndex).IsEqualTo(2);
        await Assert.That(editor.InheritApproval).IsTrue();
        editor.InheritApproval = false;
        editor.EffectiveApproval = true;
        await Assert.That(editor.CreateEdit().RequireDeliveryApproval).IsTrue();
        editor.InheritApproval = true;
        await Assert.That(editor.CreateEdit().RequireDeliveryApproval).IsNull();
        editor.InheritApproval = false;
        editor.EffectiveApproval = true;

        await service.EditDefinitionAsync(
            fixture.Root,
            stateId,
            project,
            created.Id,
            created.Current.Revision,
            editor.CreateEdit(),
            CancellationToken.None).ConfigureAwait(false);

        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var updated = view.Tasks.Single();
        await Assert.That(updated.Status).IsEqualTo(PreparedTaskStatus.Backlog);
        await Assert.That(updated.Task.Current.ConfirmationItems).IsNull();
        await Assert.That(updated.Task.Current.DeliveryMode).IsEqualTo(TaskDeliveryMode.PullRequestMerge);
        await Assert.That(updated.Task.Current.RequireDeliveryApproval).IsTrue();
        var inherited = new TaskDefinitionEditor(editor.Key, created.Current, [], inheritedApproval: true);
        await Assert.That(inherited.EffectiveApproval).IsTrue();
        inherited.InheritApproval = false;
        inherited.EffectiveApproval = false;
        await Assert.That(inherited.CreateEdit().RequireDeliveryApproval).IsFalse();
        inherited.InheritApproval = true;
        await Assert.That(inherited.EffectiveApproval).IsTrue();
    }

    [Test]
    public async Task ConsecutiveHumanDraftEditsCoalesceInPlaceAndValidateRemainsEnabledAcrossRefreshAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var created = await service.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest("Draft task", "Development", "", "Context", ["src/A.cs",], [],
                [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "Deliverable"),
            CancellationToken.None).ConfigureAwait(false);

        await service.EditDefinitionAsync(
            fixture.Root,
            stateId,
            project,
            created.Id,
            created.Current.Revision,
            new TaskDefinitionEdit("Draft task 2", "", "Second ctx", ["src/A.cs",], [],
                [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "Deliverable", TargetBranch: "main"),
            CancellationToken.None).ConfigureAwait(false);

        await service.EditDefinitionAsync(
            fixture.Root,
            stateId,
            project,
            created.Id,
            created.Current.Revision,
            new TaskDefinitionEdit("Draft task 3", "", "Third ctx", ["src/A.cs",], [],
                [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "Deliverable", TargetBranch: "main"),
            CancellationToken.None).ConfigureAwait(false);

        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var persisted = view.Tasks.Single().Task;
        await Assert.That(persisted.Revisions.Count).IsEqualTo(1);
        await Assert.That(persisted.Current.Revision).IsEqualTo(1);
        await Assert.That(persisted.Current.Title).IsEqualTo("Draft task 3");
        await Assert.That(persisted.Current.Context).IsEqualTo("Third ctx");

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance, service);
            var window = new DevAgents.Desktop.Views.MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                await WaitForProjectTasksAsync(model.Browser, 1).ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var initialRow = model.Browser.ProjectTasks.Single();
                model.Browser.OpenTaskDetail(initialRow);
                await Assert.That(model.Browser.ApplyPrimaryTaskActionCommand.CanExecute(model.Browser.SelectedTask)).IsTrue();
                await Assert.That(model.Browser.ValidateTaskRowCommand.CanExecute(model.Browser.SelectedTask)).IsTrue();

                // Simulate background task refresh producing a new TaskOverview instance after an edit.
                await service.EditDefinitionAsync(
                    fixture.Root,
                    stateId,
                    project,
                    created.Id,
                    persisted.Current.Revision,
                    new TaskDefinitionEdit("Draft task 4", "", "Fourth ctx", ["src/A.cs",], [],
                        [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "Deliverable", TargetBranch: "main"),
                    CancellationToken.None).ConfigureAwait(true);
                await model.Browser.RefreshTaskDataAsync().ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.SelectedTask).IsNotNull();
                await Assert.That(ReferenceEquals(model.Browser.SelectedTask, initialRow)).IsFalse();
                await Assert.That(model.Browser.ApplyPrimaryTaskActionCommand.CanExecute(initialRow)).IsTrue();
                await Assert.That(model.Browser.ApplyPrimaryTaskActionCommand.CanExecute(model.Browser.SelectedTask)).IsTrue();
                await Assert.That(model.Browser.ValidateTaskRowCommand.CanExecute(model.Browser.SelectedTask)).IsTrue();
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task GitCheckoutInspectorListsLocalAndSlashBranchesAsync()
    {
        var repoDir = Path.Combine(Path.GetTempPath(), $"devagents-branches-{Guid.NewGuid():N}");
        Directory.CreateDirectory(repoDir);
        try
        {
            await RunGitAsync(repoDir, ["init", "-b", "main",]).ConfigureAwait(false);
            await RunGitAsync(
                repoDir,
                ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--allow-empty", "-m", "init",])
                .ConfigureAwait(false);
            await RunGitAsync(repoDir, ["branch", "feat/test-branch",]).ConfigureAwait(false);

            var inspector = new GitCheckoutInspector();
            var branches = await inspector.ListBranchesAsync(repoDir, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(branches).Contains("main");
            await Assert.That(branches).Contains("feat/test-branch");
        }
        finally
        {
            if (Directory.Exists(repoDir))
            {
                foreach (var file in Directory.EnumerateFiles(repoDir, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(repoDir, true);
            }
        }
    }

    private static async Task RunGitAsync(string workingDirectory, string[] args)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)!;
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(process.ExitCode).IsEqualTo(0);
    }

    [Test]
    public async Task ManualTaskSkipsTargetDriftBlockerStatusIconOmitsWarningAndAllowsEditingRelatedWorkAsync()
    {
        var baseTask = new PreparedTask(1,
            [new(1, "Development", "Task 1", "Obj", "Ctx", ["src/A.cs",], [],
                [new("AC-1", "Out", "Proof", TaskCriterionKind.Outcome),], "main", "rev1", [], [], "Deliv", IsManual: true),],
            null);
        var converter = new TaskDisplayStatusConverter();
        await Assert.That(converter.Convert(
            new TaskOverview(baseTask, PreparedTaskStatus.Backlog, "Sync stale"),
            typeof(object),
            "Warning",
            System.Globalization.CultureInfo.InvariantCulture)).IsNotEqualTo(true);
        var tooltip = converter.Convert(
            new TaskOverview(baseTask, PreparedTaskStatus.Backlog, "Sync stale"),
            typeof(string),
            "Tooltip",
            System.Globalization.CultureInfo.InvariantCulture) as string;
        await Assert.That(tooltip?.Contains("Sync stale", StringComparison.Ordinal) == true).IsTrue();

        var doneTask = baseTask with
        {
            QueueOrder = 1,
            WorkflowRevisions =
            [
                new TaskWorkflowRevision(1, baseTask.Current.Revision,
                [
                    new TaskWorkflowStage(1, "Delivery", TaskWorkflowStageKind.Delivery,
                    [
                        new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent,
                            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "rev1", "Delivered", []),
                    ]),
                ],
                []),
            ],
        };
        await Assert.That(doneTask.IsDone).IsTrue();
        await Assert.That(TaskStatusPresentation.Resolve(doneTask)).IsEqualTo(TaskDisplayStatus.Done);

        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var issue = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var dep = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Prereq task", "Development", "Obj", "Ctx", ["src/P.cs",], [],
                [new("AC-1", "Out", "Proof", TaskCriterionKind.Outcome),], "main", "Deliv 1"),
            CancellationToken.None).ConfigureAwait(false);
        var target = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Main task", "Development", "Obj", "Ctx", ["src/M.cs",], [],
                [new("AC-1", "Out", "Proof", TaskCriterionKind.Outcome),], "main", "Deliv 2"),
            CancellationToken.None).ConfigureAwait(false);

        await service.EditDefinitionAsync(fixture.Root, stateId, project, target.Id, target.Current.Revision,
            new TaskDefinitionEdit(
                target.Current.Title,
                target.Current.Objective,
                target.Current.Context,
                target.Current.Scope,
                target.Current.Constraints,
                target.Current.AcceptanceCriteria,
                target.Current.Deliverable,
                TargetBranch: "main",
                LinkedIssues: [issue.Reference,],
                UpdateLinkedIssues: true,
                Prerequisites: [new(dep.Id, null, dep.Current.Deliverable, dep.Current.TargetBranch),],
                UpdatePrerequisites: true),
            CancellationToken.None).ConfigureAwait(false);

        var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var updatedTarget = view.Tasks.Single(t => t.Task.Id == target.Id).Task;
        await Assert.That(updatedTarget.Current.Sources.Single().Source).IsEqualTo(issue.Reference);
        await Assert.That(updatedTarget.Current.Prerequisites.Single().TaskId).IsEqualTo(dep.Id);

        // Removing linked issue and prerequisite works cleanly.
        await service.EditDefinitionAsync(fixture.Root, stateId, project, target.Id, updatedTarget.Current.Revision,
            new TaskDefinitionEdit(
                updatedTarget.Current.Title,
                updatedTarget.Current.Objective,
                updatedTarget.Current.Context,
                updatedTarget.Current.Scope,
                updatedTarget.Current.Constraints,
                updatedTarget.Current.AcceptanceCriteria,
                updatedTarget.Current.Deliverable,
                TargetBranch: "main",
                LinkedIssues: [],
                UpdateLinkedIssues: true,
                Prerequisites: [],
                UpdatePrerequisites: true),
            CancellationToken.None).ConfigureAwait(false);

        var afterRemove = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false))
            .Tasks.Single(t => t.Task.Id == target.Id).Task;
        await Assert.That(afterRemove.Current.Sources).IsEmpty();
        await Assert.That(afterRemove.Current.Prerequisites).IsEmpty();

        // Cancelled filter chip defaults to active and can be toggled to reveal cancelled tasks.
        await service.ControlAsync(project, dep.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance, service);
            var window = new DevAgents.Desktop.Views.MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var notifiedSummary = model.Browser.TaskSummary;
                model.Browser.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(model.Browser.TaskSummary))
                    {
                        return;
                    }

                    notifiedSummary = model.Browser.TaskSummary;
                };
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                await WaitForProjectTasksAsync(model.Browser, 2).ConfigureAwait(true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.TaskFilter.Archive).IsEqualTo(ArchiveFilter.Active);
                await Assert.That(model.Browser.TaskFilter.ShowArchive).IsTrue();
                await Assert.That(notifiedSummary).IsSameReferenceAs(model.Browser.TaskSummary);
                await Assert.That(model.Browser.TaskSummary.ActiveTotal).IsEqualTo(1);
                await Assert.That(model.Browser.TaskSummary.ArchivedTotal).IsEqualTo(1);
                await Assert.That(model.Browser.TaskSummary.HasActive).IsTrue();
                await Assert.That(model.Browser.TaskSummary.HasArchived).IsTrue();
                await Assert.That(model.Browser.TaskSummary.All.Sum(choice => choice.Count)).IsEqualTo(2);
                await Assert.That(model.Browser.TaskSummary.Archived.Sum(choice => choice.Count)).IsEqualTo(1);
                await Assert.That(model.Browser.VisibleProjectTasks.Count).IsEqualTo(1);

                var filter = model.Browser.TaskFilter;
                filter.ToggleStatusCommand.Execute(TaskDisplayStatus.Cancelled);
                await Assert.That(filter.ShowArchive).IsFalse();
                await Assert.That(filter.Matches(TaskDisplayStatus.Cancelled)).IsTrue();
                filter.ToggleStatusCommand.Execute(TaskDisplayStatus.Cancelled);
                await Assert.That(filter.ShowArchive).IsTrue();
                await Assert.That(filter.Matches(TaskDisplayStatus.Cancelled)).IsFalse();
                filter.SelectArchiveCommand.Execute(ArchiveFilter.Archived);
                await Assert.That(model.Browser.TaskFilter.Archive).IsEqualTo(ArchiveFilter.Archived);
                await Assert.That(model.Browser.TaskFilter.ShowArchive).IsTrue();
                await Assert.That(model.Browser.VisibleProjectTasks.Count).IsEqualTo(1);
                await Assert.That(model.Browser.VisibleProjectTasks[0].Task.Id).IsEqualTo(dep.Id);

                model.Browser.ToggleHideCancelledTasksCommand.Execute(null);
                await Assert.That(model.Browser.TaskFilter.Archive).IsEqualTo(ArchiveFilter.Active);
                await Assert.That(model.Browser.VisibleProjectTasks.Count).IsEqualTo(1);

                model.Browser.TaskFilter.SelectArchiveCommand.Execute(ArchiveFilter.All);
                await Assert.That(model.Browser.TaskFilter.Archive).IsEqualTo(ArchiveFilter.All);
                await Assert.That(model.Browser.TaskFilter.ShowArchive).IsFalse();
                await Assert.That(model.Browser.VisibleProjectTasks.Count).IsEqualTo(2);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task CancelledPrerequisiteBlocksDownstreamAndRequiresRevalidationWhileDoneUnblocksAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(RuntimeKind.Gemini, "gemini-2.5-pro", null, "s1", "r1", AgentRunStatus.Completed, false,
                """{"isComplete":true,"summary":"Validated cleanly","issues":[]}""", [], null),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var prereq = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Prereq A", "Development", "Obj A", "Ctx A", ["src/A.cs",], [],
                [new("AC-1", "Out A", "Proof A", TaskCriterionKind.Outcome),], "main", "Deliv A"),
            CancellationToken.None).ConfigureAwait(false);
        var downstream = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Downstream B", "Development", "Obj B", "Ctx B", ["src/B.cs",], [],
                [new("AC-1", "Out B", "Proof B", TaskCriterionKind.Outcome),], "main", "Deliv B"),
            CancellationToken.None).ConfigureAwait(false);

        await service.EditDefinitionAsync(fixture.Root, stateId, project, downstream.Id, downstream.Current.Revision,
            new TaskDefinitionEdit(
                downstream.Current.Title,
                downstream.Current.Objective,
                downstream.Current.Context,
                downstream.Current.Scope,
                downstream.Current.Constraints,
                downstream.Current.AcceptanceCriteria,
                downstream.Current.Deliverable,
                TargetBranch: "main",
                Prerequisites: [new(prereq.Id, null, prereq.Current.Deliverable, prereq.Current.TargetBranch),],
                UpdatePrerequisites: true),
            CancellationToken.None).ConfigureAwait(false);

        await service.QueueAsync(project, prereq.Id, CancellationToken.None).ConfigureAwait(false);
        await service.QueueAsync(project, downstream.Id, CancellationToken.None).ConfigureAwait(false);

        // Cancel Prereq A -> moves to archive/ and blocks Downstream B.
        await service.ControlAsync(project, prereq.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        var archiveFile = Path.Combine(fixture.Checkout, ".devagents", "tasks", "archive", $"task-{prereq.Id}.json");
        await Assert.That(File.Exists(archiveFile)).IsTrue();

        var blockedView = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var blockedB = blockedView.Tasks.Single(item => item.Task.Id == downstream.Id);
        await Assert.That(blockedB.Status).IsEqualTo(PreparedTaskStatus.Blocked);
        await Assert.That(blockedB.Blocker).Contains($"&{prereq.Id}");
        await Assert.That(blockedB.CanQueue).IsFalse();
        await Assert.That(() => service.QueueAsync(project, downstream.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();

        // Validate while cancelled prerequisite is still attached -> fails deterministically without AI.
        var failedValidation = await service.ValidateTaskAsync(fixture.Root, stateId, project, downstream.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(failedValidation.IsComplete).IsFalse();
        await Assert.That(failedValidation.UsedAiReview).IsFalse();
        await Assert.That(failedValidation.Issues.Any(item => item.AffectedArea == nameof(TaskDefinition.Prerequisites))).IsTrue();

        // Remove cancelled prerequisite -> transitions from Blocked to NeedsConfirmation until validated.
        var afterFailedVal = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false))
            .Tasks.Single(item => item.Task.Id == downstream.Id);
        await service.EditDefinitionAsync(fixture.Root, stateId, project, downstream.Id, afterFailedVal.Task.Current.Revision,
            new TaskDefinitionEdit(
                afterFailedVal.Task.Current.Title,
                afterFailedVal.Task.Current.Objective,
                afterFailedVal.Task.Current.Context,
                afterFailedVal.Task.Current.Scope,
                afterFailedVal.Task.Current.Constraints,
                afterFailedVal.Task.Current.AcceptanceCriteria,
                afterFailedVal.Task.Current.Deliverable,
                TargetBranch: "main",
                Prerequisites: [],
                UpdatePrerequisites: true),
            CancellationToken.None).ConfigureAwait(false);

        var needsValView = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var needsValB = needsValView.Tasks.Single(item => item.Task.Id == downstream.Id);
        await Assert.That(needsValB.Status).IsEqualTo(PreparedTaskStatus.NeedsConfirmation);
        await Assert.That(() => service.QueueAsync(project, downstream.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();

        // Validate after removing cancelled prerequisite -> clears ConfirmationItems and allows queueing.
        var passedValidation = await service.ValidateTaskAsync(fixture.Root, stateId, project, downstream.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(passedValidation.IsComplete).IsTrue();

        await service.QueueAsync(project, downstream.Id, CancellationToken.None).ConfigureAwait(false);
        var readyB = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false))
            .Tasks.Single(item => item.Task.Id == downstream.Id);
        await Assert.That(readyB.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(TaskWorkflowStateStore.HasPassedValidationForCurrentDefinition(readyB.Task)).IsTrue();

        // Done prerequisite unblocks downstream task.
        var doneTask = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Done C", "Development", "Obj C", "Ctx C", ["src/C.cs",], [],
                [new("AC-1", "Out C", "Proof C", TaskCriterionKind.Outcome),], "main", "Deliv C"),
            CancellationToken.None).ConfigureAwait(false);
        var unblockedTask = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Unblocked D", "Development", "Obj D", "Ctx D", ["src/D.cs",], [],
                [new("AC-1", "Out D", "Proof D", TaskCriterionKind.Outcome),], "main", "Deliv D"),
            CancellationToken.None).ConfigureAwait(false);

        var uow = await store.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (uow.ConfigureAwait(false))
        {
            var markedDone = uow.Data.Tasks.Single(item => item.Id == doneTask.Id) with
            {
                QueueOrder = 99,
                WorkflowRevisions =
                [
                    new TaskWorkflowRevision(1, doneTask.Current.Revision,
                    [
                        new TaskWorkflowStage(1, "Delivery", TaskWorkflowStageKind.Delivery,
                        [
                            new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent,
                                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, doneTask.Current.PlanningRevision, "Delivered", []),
                        ]),
                    ],
                    []),
                ],
            };
            await uow.CommitAsync(uow.Data with
            {
                Tasks = uow.Data.Tasks.Select(item => item.Id == doneTask.Id ? markedDone : item).ToArray(),
            }, CancellationToken.None).ConfigureAwait(false);
        }

        await service.EditDefinitionAsync(fixture.Root, stateId, project, unblockedTask.Id, unblockedTask.Current.Revision,
            new TaskDefinitionEdit(
                unblockedTask.Current.Title,
                unblockedTask.Current.Objective,
                unblockedTask.Current.Context,
                unblockedTask.Current.Scope,
                unblockedTask.Current.Constraints,
                unblockedTask.Current.AcceptanceCriteria,
                unblockedTask.Current.Deliverable,
                TargetBranch: "main",
                Prerequisites: [new(doneTask.Id, null, doneTask.Current.Deliverable, doneTask.Current.TargetBranch),],
                UpdatePrerequisites: true),
            CancellationToken.None).ConfigureAwait(false);

        await service.QueueAsync(project, unblockedTask.Id, CancellationToken.None).ConfigureAwait(false);
        var unblockedView = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false))
            .Tasks.Single(item => item.Task.Id == unblockedTask.Id);
        await Assert.That(unblockedView.Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(unblockedView.CanPause).IsTrue();
        await Assert.That(TaskStatusPresentation.Resolve(unblockedView)).IsEqualTo(TaskDisplayStatus.Queued);
    }

    private static async Task WaitForProjectTasksAsync(WorkspaceBrowserViewModel browser, int expectedCount)
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(WorkspaceBrowserViewModel.ProjectTasks)
                || browser.ProjectTasks.Count < expectedCount)
            {
                return;
            }

            loaded.TrySetResult();
        }

        browser.PropertyChanged += OnChanged;
        try
        {
            await browser.RefreshTaskDataAsync().ConfigureAwait(true);
            if (browser.ProjectTasks.Count < expectedCount)
            {
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }
        }
        finally
        {
            browser.PropertyChanged -= OnChanged;
        }
    }
}