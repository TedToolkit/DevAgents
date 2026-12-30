// -----------------------------------------------------------------------
// <copyright file="DesktopSampleWorkflowTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using System.Text.Json;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Agents.Planning;
using DevAgents.Application.Agents;
using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Projects;
using DevAgents.Application.Reviews;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Workspaces;
using DevAgents.Samples;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Tests;

internal sealed class DesktopSampleWorkflowTests
{
    [Test]
    public async Task ClosingSampleRemovesReadOnlyGitObjectsAsync()
    {
        string session;
        using (var workspace = new SampleWorkspace(Path.Combine(AppContext.BaseDirectory, "samples", "desktop")))
        {
            session = workspace.Session.FullName;
            var checkout = Path.Combine(session, "scratch");
            await DebugDesktopStorage.InitializeCheckoutAsync(checkout, CancellationToken.None).ConfigureAwait(false);
            var objects = Path.Combine(checkout, ".git", "objects");
            await Assert.That(Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories).Any()).IsTrue();
        }

        await Assert.That(Directory.Exists(session)).IsFalse();
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task TrialFeedbackStartsOneLocalReworkAndReturnsForApprovalAsync()
    {
        var fixture = new RuntimeFixture();
        fixture.RunHook = async (request, _) =>
        {
            await Assert.That(request.Prompt).Contains("Change the prefix to Notes.");
            return fixture.Result with { FinalResponse = """{"verdict":"Approved","summary":"LGTM","findings":[]}""", };
        };
        fixture.WriteRunHook = async (request, token) =>
        {
            await Assert.That(request.Prompt).Contains("Change the prefix to Notes.");
            foreach (var file in new[] { "src/Items.ps1", "tests/Items.Tests.ps1", })
            {
                var path = Path.Combine(request.WorkingDirectory, file);
                var text = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
                await File.WriteAllTextAsync(path, text.Replace("Notebook - ", "Notes - ", StringComparison.Ordinal), token)
                    .ConfigureAwait(false);
            }

            return fixture.Result with { FinalResponse = "Updated title prefix and regression test.", };
        };

        using var runtime = fixture.CreateService();
        var services = SampleDesktop.Create(items => items.AddSingleton<IAgentExecutionGateway>(fixture.CreateWorkflow(runtime)));
        await using var lifetime = services.ConfigureAwait(false);
        var target = services.GetRequiredService<AgentActivityTarget>();
        var tasks = services.GetRequiredService<ITaskService>();
        var coordinator = (TaskWorkflowExecutionCoordinator)services.GetRequiredService<ITaskWorkflowExecutor>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        var id = target.ObjectId!.Value;
        var before = (await tasks.ReadAsync(target.Project, token).ConfigureAwait(false)).Tasks.Single(row => row.Task.Id == id).Task;
        var request = before.Delivery!.ApprovalRequestId!.Value;
        var after = await DesktopHeadlessAppBuilder.DispatchAsync<PreparedTask>(async () =>
        {
            var model = services.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                while (model.Browser.IsCatalogLoading || model.Browser.VisibleAggregateTasks.Count == 0)
                {
                    await Task.Delay(20, token).ConfigureAwait(true);
                }

                await Assert.That(await model.Browser.NavigateToActivityTargetAsync(target).ConfigureAwait(true)).IsTrue();
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                var panel = window.GetVisualDescendants().OfType<TaskDeliveryView>().Single(item => item.IsEffectivelyVisible);
                var action = panel.FindControl<SplitButton>("DeliveryAction")!;
                action.RaiseEvent(new RoutedEventArgs(SplitButton.ClickEvent));
                await Assert.That(model.IsComposingFeedback).IsTrue();
                model.Prompt = "Change the prefix to Notes.";
                await Assert.That(fixture.WriteRunCalls).IsEqualTo(0);
                action.RaiseEvent(new RoutedEventArgs(SplitButton.ClickEvent));
                await model.RequestDeliveryChangesCommand.ExecutionTask!.WaitAsync(token).ConfigureAwait(true);
                await Assert.That(model.Browser.DecisionError).IsEmpty();
                await Assert.That(model.Prompt).IsEmpty();
                await Assert.That(model.IsComposingFeedback).IsFalse();
                var chatHost = window.FindControl<Border>("InlineChatHost")!;
                await Assert.That(chatHost.Child == window.FindControl<Border>("ChatComposer")).IsTrue();
                await coordinator.WaitForIdleAsync(target.ProjectStateId, id, token).ConfigureAwait(true);
                var updated = await tasks.ReadAsync(target.Project, token).ConfigureAwait(true);
                return updated.Tasks.Single(row => row.Task.Id == id).Task;
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }
        }, token).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        await Assert.That(fixture.WriteRunCalls).IsEqualTo(1);
        await Assert.That(after.Delivery?.DeliveryPhase).IsEqualTo(TaskDeliveryPhases.AWAITING_APPROVAL)
            .Because(after.Delivery?.StatusMessage ?? "Missing trial");
        await Assert.That(after.Delivery!.ApprovalRequestId).IsNotEqualTo(request);
        await Assert.That(after.Delivery.LastCommitSha).IsNotEqualTo(before.Delivery.LastCommitSha);
        await Assert.That(after.Delivery.Artifacts?.BundleId).IsNotEqualTo(before.Delivery.Artifacts!.BundleId);
        await Assert.That(after.Delivery.PullRequestUrl).IsNull();
    }

    [Test]
    public async Task NotebookTaskExecutesAndDeliversLocallyAsync()
    {
        var runtime = new RuntimeFixture();
        string[] files = ["src/Items.ps1", "tests/Items.Tests.ps1",];
        var plan = new TaskWorkflowPlanPayload("CodeTdd", "Markdown export", files,
            [new TaskWorkflowSlicePlanPayload("Export", "Render titles", ["AC-1",], files),]);
        runtime.RunHook = (request, _) =>
        {
            var reply = request.Prompt switch
            {
                var p when p.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase)
                    => """{"isComplete":true,"summary":"Complete","issues":[]}""",
                var p when p.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase)
                    => """{"verdict":"Approved","summary":"LGTM","findings":[]}""",
                _ => JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload),
            };
            return Task.FromResult(runtime.Result with { FinalResponse = reply, });
        };
        runtime.WriteRunHook = async (request, ct) =>
        {
            if (request.Prompt.Contains("TDD REFACTOR", StringComparison.Ordinal))
            {
                await Assert.That(request.ResumeSessionId).IsEqualTo(runtime.Result.SessionId);
                return runtime.Result with { FinalResponse = "No simplification needed.", };
            }

            var red = runtime.WriteRunCalls == 1;
            var file = red ? "tests/Items.Tests.ps1" : "src/Items.ps1";
            var change = red
                ? """
                  if (-not (Get-Command ConvertTo-NoteList -ErrorAction SilentlyContinue)) { throw 'Assertion failed: missing export' }
                  if ((@(ConvertTo-NoteList -Items $items) -join ',') -cne '- First note,- Another note') { throw 'List' }
                  if (@(ConvertTo-NoteList -Items @()).Count -ne 0) { throw 'Empty list' }
                  """
                : """function ConvertTo-NoteList { param([object[]]$Items) foreach ($item in $Items) { "- $($item.Title)" } }""";
            await File.AppendAllTextAsync(Path.Combine(request.WorkingDirectory, file), $"\n{change}\n", ct).ConfigureAwait(false);
            return runtime.Result with { FinalResponse = $"Updated {file}.", };
        };

        using var settings = runtime.CreateService();
        var services = SampleDesktop.Create(items => items.AddSingleton<IAgentExecutionGateway>(runtime.CreateWorkflow(settings)));
        await using var lifetime = services.ConfigureAwait(false);
        await Assert.That(services.GetService<ITaskDeliveryPublisher>()).IsNull();
        await Assert.That(services.GetService<IPlatformIssuePublisher>()).IsNull();
        await Assert.That(services.GetService<IReviewProviderClient>()).IsNull();
        await Assert.That(services.GetServices<IProjectProvider>().Single()).IsTypeOf<SampleWorkspace>();
        await Assert.That(services.GetServices<IHostCredentialStore>().Single()).IsTypeOf<SampleWorkspace>();
        await Assert.That(services.GetServices<IGitCheckoutInspector>().Single()).IsTypeOf<SampleWorkspace>();
        var workspace = services.GetRequiredService<IWorkspaceService>().State;
        var project = workspace.Projects.Single(p => p.Registration.LastKnownFullName == "Sample/Notebook").Registration;
        var checkout = Path.Combine(workspace.Root!, project.CheckoutPath);
        var worktrees = services.GetServices<ITaskWorktreeManager>().Single();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        var remote = await GitWorktreeUtilities.RunGitAsync(checkout, ["remote",], token).ConfigureAwait(false);
        await Assert.That(remote.ExitCode).IsEqualTo(0);
        await Assert.That(remote.Stdout.Trim()).IsEmpty();
        var protocol = await GitWorktreeUtilities.RunGitAsync(checkout, ["config", "--local", "protocol.allow",], token)
            .ConfigureAwait(false);
        await Assert.That(protocol.Stdout.Trim()).IsEqualTo("never");
        var tasks = services.GetRequiredService<ITaskService>();
        var coordinator = (TaskWorkflowExecutionCoordinator)services.GetRequiredService<ITaskWorkflowExecutor>();
        var task = (await tasks.ReadAsync(project.Identity, token).ConfigureAwait(false)).Tasks
            .Single(item => item.Task.Current.Title == "Export note titles as a Markdown list").Task;
        await tasks.ControlAsync(project.Identity, task.Id, TaskControlAction.Start, token).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(project.ProjectStateId, task.Id, token).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        var store = services.GetRequiredService<ITaskRepository>();
        var data = await store.ReadAsync(project.ProjectStateId, project.Identity, checkout, token).ConfigureAwait(false);
        var result = data.Tasks.Single(item => item.Id == task.Id);
        var last = result.WorkflowRevisions![^1].Stages[^1].Attempts[^1];
        await Assert.That(last.State).IsEqualTo(TaskWorkflowAttemptState.Passed).Because(last.Summary ?? "Local delivery");
        await Assert.That(result.Delivery?.DeliveryPhase).IsEqualTo(TaskDeliveryPhases.DELIVERED_LOCAL);
        await Assert.That(result.IsDone).IsTrue();
        await Assert.That(runtime.WriteRunCalls).IsEqualTo(3);
        var stages = result.WorkflowRevisions[^1].Slices.Single().Stages;
        var red = stages.Single(stage => stage.Kind == TaskWorkflowStageKind.Test).Attempts[^1];
        var green = stages.Single(stage => stage.Kind == TaskWorkflowStageKind.Implementation).Attempts[^1];
        await Assert.That(red.Evidence.Single().Summary).Contains("Behavioral Red failure confirmed");
        var checks = stages.Where(stage => stage.Kind == TaskWorkflowStageKind.Verification).ToArray();
        await Assert.That(checks.Length).IsEqualTo(2);
        foreach (var check in checks)
        {
            await Assert.That(check.Attempts.Single().Evidence.Single().Summary).Contains("build/verify.ps1");
        }
        await Assert.That(red.CandidateRevision).IsNotEqualTo(green.CandidateRevision);
        var head = await GitWorktreeUtilities.RunGitAsync(checkout, ["rev-parse", result.Delivery!.BranchName,], token)
            .ConfigureAwait(false);
        await Assert.That(head.ExitCode).IsEqualTo(0);
        await Assert.That(head.Stdout.Trim()).IsEqualTo(result.Delivery.LastCommitSha);
        await Assert.That(result.Delivery.LastCommitSha).IsNotEqualTo(task.Current.PlanningRevision);
        await Assert.That(result.Delivery.PullRequestUrl).IsNull();
        await Assert.That(result.Delivery.WorktreePath).StartsWith(checkout);
        await CheckLocalOnlyAsync(worktrees, checkout, task.Current.PlanningRevision, token).ConfigureAwait(false);
    }

    private static async Task CheckLocalOnlyAsync(ITaskWorktreeManager worktrees, string checkout, string initial,
        CancellationToken token)
    {
        // Even an accidentally configured origin must not enable remote integration.
        var path = Path.Combine(checkout, ".git", "absent-remote");
        var add = await GitWorktreeUtilities.RunGitAsync(checkout, ["remote", "add", "origin", path,], token)
            .ConfigureAwait(false);
        await Assert.That(add.ExitCode).IsEqualTo(0);
        foreach (var platform in Enum.GetValues<RepositoryPlatform>())
        {
            await Assert.That(() => worktrees.PushBranchAsync(checkout, "main", initial, null, platform, token))
                .Throws<InvalidOperationException>().WithMessageContaining("Remote publication is disabled", StringComparison.Ordinal);
            var local = await worktrees.FetchTargetBranchHeadAsync(checkout, "main", null, platform, token)
                .ConfigureAwait(false);
            await Assert.That(local).IsEqualTo(initial);
            var direct = await worktrees.PushDirectToTargetBranchAsync(
                checkout, checkout, "main", initial, null, platform, token).ConfigureAwait(false);
            await Assert.That(direct).IsEqualTo(initial);
        }
    }
}
#endif