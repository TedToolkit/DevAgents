// -----------------------------------------------------------------------
// <copyright file="TasksPage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class TasksPage(Widgets ui, ITaskService tasks, WorkspaceModel model, UiJobs jobs, Navigation nav,
    WorkSummary summary)
{
    private TaskEditor? _editor;

    private TaskValidationResult? _validation;

    private string _title = "";

    private string _objective = "";

    private string _proof = "";

    private string _feedback = "";

    private (Guid, int, Guid?) _target;

    private TaskDeliveryDiffSummary? _diff;

    private TaskDeliveryFileDiff? _file;

    public void Filters()
    {
        var filter = summary.Tasks;
        if (filter.Status is not null || filter.Archive == true)
        {
            if (ui.Action($"{filter.Status?.ToString() ?? "Archived"}   ×"))
            {
                filter.Select(false);
            }

            return;
        }

        var archived = filter.Archive is null;
        if (!ui.Check("Show archived", ref archived))
        {
            return;
        }

        filter.Select(archived ? null : false);
    }

    public void Draw(IReadOnlyList<ProjectData> projects, Location route, string search)
    {
        if (!route.Detail && model.Selected is { } selected && Gui.CollapsingHeader("New task"))
        {
            Create(selected);
        }

        var count = 0;
        foreach (var project in projects)
        {
            if (project.Tasks is not { } data)
            {
                continue;
            }

            using var group = ImGuiRaii.ID(project.Registration.ProjectStateId.ToString());
            foreach (var request in data.Preparations)
            {
                if (request.Id == route.Preparation)
                {
                    ui.Heading($"Preparation   ·   {request.Status}");
                    ui.Wrap(request.Rationale);
                    ui.Hint(request.Diagnostic);
                    foreach (var id in request.TaskIds)
                    {
                        if (ui.Action($"Task {id}"))
                        {
                            nav.Go(new(project.Identity, ChatTabKind.Tasks, id));
                        }
                    }

                    return;
                }

                if (!route.Detail && summary.Tasks.Status is null && summary.Tasks.Archive != true
                    && request.TaskIds.Count == 0
                    && Gui.Selectable($"Preparation   ·   {request.Status}   {project.Name}##{request.Id}"))
                {
                    nav.Go(new(project.Identity, ChatTabKind.Tasks, Preparation: request.Id));
                }
            }

            foreach (var item in data.Tasks)
            {
                var task = item.Task;
                if (route.Detail)
                {
                    if (route.Item == task.Id)
                    {
                        Detail(project, item);
                        return;
                    }

                    continue;
                }

                var line = $"{task.DisplayReference}   {task.Current.Title}";
                if (!summary.Tasks.Matches(summary.Status(item))
                    || !(project.Name + line + item.Status).Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                count++;
                using var id = ImGuiRaii.ID(task.Id);
                ui.RowMarker(item.IsRunning ? Glyph.Activity : Glyph.Clock);
                if (ui.ListRow("task", task.Current.Title, project.ShortName, task.DisplayReference, Glyph.Branch,
                    $"{task.Current.TargetBranch}     {summary.Status(item)}    {item.Blocker}", 95))
                {
                    nav.Go(new(project.Identity, ChatTabKind.Tasks, task.Id));
                }

                if (ui.RowAction("Queue", item.CanQueue && !jobs.Busy("Queue")))
                {
                    jobs.Confirm($"Queue {task.DisplayReference}?", () =>
                        Change("Queue", ct => tasks.QueueAsync(project.Identity, task.Id, ct)));
                }

                Gui.Separator();
            }
        }

        if (count != 0)
        {
            return;
        }

        ui.Hint("No matching tasks.");
    }

    private void Create(ProjectData project)
    {
        Gui.InputText("Title", ref _title, 512);
        Gui.InputTextMultiline("Objective", ref _objective, 8192, new Vector2(-120 * ui.Scale, 75 * ui.Scale));
        Gui.InputText("Proof", ref _proof, 2048);
        var registration = project.Registration;
        var branch = registration.TargetBranchOverride ?? registration.LastKnownDefaultBranch;
        if (!ui.Action($"Create on {branch}", !jobs.Busy("Create") && _title.Length > 0 && _objective.Length > 0 && _proof.Length > 0))
        {
            return;
        }

        var request = new TaskCreateRequest(_title, "Development", _objective, _objective, [_objective,], [],
            [new("AC1", _objective, _proof),], branch, _objective);
        jobs.Run("Create", async ct =>
        {
            await tasks.CreateManualTaskAsync(model.Root!, registration.ProjectStateId, project.Identity, request, ct)
                .ConfigureAwait(true);
            model.Reload();
            _title = "";
            _objective = "";
            _proof = "";
        });
    }

    private void Detail(ProjectData project, TaskOverview item)
    {
        var task = item.Task;
        var root = model.Root!;
        var id = project.Registration.ProjectStateId;
        var key = (id, task.Id, task.Delivery?.ApprovalRequestId);
        if (key != _target)
        {
            _target = key;
            _feedback = "";
            _editor = null;
            _validation = null;
            _diff = null;
            _file = null;
        }

        ui.Heading($"{task.DisplayReference}   {task.Current.Title}");
        ui.Hint($"{item.Status}   ·   {task.Current.TargetBranch}   ·   revision {task.Current.Revision}");
        ui.Hint(item.Blocker);
        if (ui.Action("Queue", item.CanQueue && !jobs.Busy("Queue")))
        {
            jobs.Confirm($"Queue {task.DisplayReference}?", () =>
                        Change("Queue", ct => tasks.QueueAsync(project.Identity, task.Id, ct)));
        }

        foreach (var action in Enum.GetValues<TaskControlAction>())
        {
            Gui.SameLine();
            var enabled = action switch
            {
                TaskControlAction.Cancel => item.CanCancel,
                TaskControlAction.Pause => item.CanPause,
                _ => !item.IsRunning && !task.IsArchived,
            };
            if (ui.Action(action.ToString(), enabled && !jobs.Busy("Control") && !item.IsSample))
            {
                jobs.Confirm($"{action} {project.Name} / {task.DisplayReference}?", () => Change("Control",
                    ct => tasks.ControlInWorkspaceAsync(root, id, project.Identity, task.Id, action, ct)));
            }
        }

        if (ui.Action("Edit definition", !item.IsRunning && !task.IsArchived && !item.IsSample))
        {
            _editor = new(task.Current);
        }

        Gui.SameLine();
        if (ui.Action("Validate", !item.IsRunning && !jobs.Busy("Validate") && !item.IsSample))
        {
            jobs.Run("Validate", async ct =>
            {
                var response = await tasks.ValidateTaskAsync(root, id, project.Identity, task.Id, ct).ConfigureAwait(true);
                if (_target != key)
                {
                    return;
                }

                _validation = response;
            });
        }

        ui.Hint(_validation?.Summary);
        foreach (var question in _validation?.Issues ?? [])
        {
            ui.Wrap(question.Question);
            ui.Hint(question.DefaultAssumption);
        }

        if (_editor is { } form)
        {
            form.Draw(ui);
            if (ui.Action("Save definition", !jobs.Busy("Edit task"), true))
            {
                var update = form.Edit();
                Change("Edit task", async ct =>
                {
                    await tasks.EditDefinitionAsync(root, id, project.Identity, task.Id, form.Revision, update, ct)
                        .ConfigureAwait(true);
                    if (_editor != form)
                    {
                        return;
                    }

                    _editor = null;
                    _validation = null;
                });
            }

            Gui.SameLine();
            if (ui.Action("Discard edits"))
            {
                _editor = null;
            }

            return;
        }

        ui.Markdown("objective", task.Current.Objective);
        ui.Wrap(task.Current.Context);
        ui.Heading("Acceptance criteria", 16);
        foreach (var criterion in task.Current.AcceptanceCriteria)
        {
            ui.Wrap($"{criterion.Id}   {criterion.Outcome}");
            ui.Hint(criterion.Proof);
        }

        foreach (var stage in task.WorkflowRevisions is [.., var last] ? last.Stages : [])
        {
            var status = stage.Attempts is [.., var newest] ? newest.State.ToString() : "";
            if (Gui.CollapsingHeader($"{stage.Title}   {status}##{stage.Id}"))
            {
                foreach (var attempt in stage.Attempts)
                {
                    ui.Hint($"{attempt.StartedAt.LocalDateTime:g}   {attempt.Actor}   {attempt.State}");
                    ui.Markdown($"{stage.Id}-{attempt.Number}", attempt.Summary);
                }
            }
        }

        if (task.Delivery is not { } delivery)
        {
            return;
        }

        ui.Heading("Delivery");
        ui.Hint($"{delivery.BranchName}   {delivery.DeliveryPhase}   {delivery.StatusMessage}");
        ui.Markdown("delivery", delivery.SummaryMarkdown);
        if (ui.Action("Inspect changes", !jobs.Busy("Diff")))
        {
            jobs.Run("Diff", async ct =>
            {
                var summary = await tasks.ReadDeliveryDiffSummaryAsync(root, id, project.Identity, task.Id, ct).ConfigureAwait(true);
                if (key != _target)
                {
                    return;
                }

                _diff = summary;
            });
        }

        ui.Hint(_diff?.UnavailableReason);
        foreach (var entry in _diff?.Files ?? [])
        {
            if (Gui.Selectable($"+{entry.Insertions}  -{entry.Deletions}   {entry.Path}"))
            {
                jobs.Run("File diff", async ct =>
                {
                    var result = await tasks.ReadDeliveryFileDiffAsync(root, id, project.Identity, task.Id, entry.Path, false, ct)
                        .ConfigureAwait(true);
                    if (key != _target)
                    {
                        return;
                    }

                    _file = result;
                });
            }
        }

        if (_file is not null)
        {
            ui.Hint(_file.Notice);
            ui.Wrap(_file.UnifiedDiff);
        }

        Gui.InputTextMultiline("##feedback", ref _feedback, 16384, new Vector2(-1, 84 * ui.Scale));
        if (delivery.ApprovalRequestId is { } request)
        {
            var changes = _feedback.Trim();
            if (ui.Action("Request changes", changes.Length > 0))
            {
                jobs.Confirm($"Request changes to {task.DisplayReference}?", () => Change("Feedback", ct =>
                    tasks.DecideDeliveryAsync(root, id, project.Identity, task.Id, request, changes, ct)));
            }

            Gui.SameLine();
            if (ui.Action("Approve delivery", changes.Length == 0))
            {
                jobs.Confirm($"Approve {task.DisplayReference} at {delivery.LastCommitSha}?", () => Change("Feedback", ct =>
                    tasks.DecideDeliveryAsync(root, id, project.Identity, task.Id, request, null, ct)));
            }
        }
        else if (ui.Action("Respond to input request", _feedback.Trim().Length > 0))
        {
            Change("Respond", ct => tasks.RespondToNeedsInputAsync(root, id, project.Identity, task.Id, _feedback, ct));
        }
    }

    private void Change(string label, Func<CancellationToken, Task> action)
    {
        jobs.Run(label, async ct =>
        {
            await action(ct).ConfigureAwait(true);
            model.Reload();
        });
    }
}