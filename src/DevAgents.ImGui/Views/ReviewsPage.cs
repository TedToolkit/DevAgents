// -----------------------------------------------------------------------
// <copyright file="ReviewsPage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class ReviewsPage(Widgets ui, IReviewWorkflowService reviews, WorkspaceModel model, Navigation nav, UiJobs jobs,
    WorkSummary summary)
{
    private readonly Dictionary<string, ReviewFindingTriageInput> _findings = [];

    private readonly Dictionary<string, bool> _threads = [];

    private (Guid, long, string?) _target;

    private ReviewWorkspaceState? _state;

    private ReviewSnapshot? _diff;

    private string _summary = "";

    private ReviewVerdict _verdict;

    private bool _openOnly = true;

    public void IncludeClosed()
    {
        _openOnly = false;
    }

    public void Filters()
    {
        var filter = summary.Reviews;
        if (filter.Status is not null || filter.Archive is not null)
        {
            var label = filter.Status?.ToString() ?? (filter.Archive == true ? "Archived" : "Active");
            if (ui.Action($"{label}   ×"))
            {
                filter.Select(null);
                _openOnly = true;
            }

            return;
        }

        ui.Check("Open only", ref _openOnly);
    }

    public void Draw(IReadOnlyList<ProjectData> projects, Location route, string search)
    {
        var count = 0;
        foreach (var project in projects)
        {
            using var group = ImGuiRaii.ID(project.Registration.ProjectStateId.ToString());
            foreach (var item in project.Project.Reviews?.Reviews ?? [])
            {
                var pr = item.PullRequest;
                if (route.Detail)
                {
                    if (route.Item == pr.Id)
                    {
                        Detail(project, pr);
                        return;
                    }

                    continue;
                }

                var line = $"#{pr.Number}   {pr.Title}";
                if ((_openOnly && !pr.IsOpen) || !summary.Reviews.Matches(project.ReviewStatus(pr.Number))
                    || !(line + project.Name + pr.Author?.Login).Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                count++;
                using var id = ImGuiRaii.ID(pr.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                ui.RowMarker(Glyph.Branch);
                if (ui.ListRow("review", pr.Title, project.ShortName, $"#{pr.Number}", Glyph.Branch,
                    $"{pr.SourceBranch}  →  {pr.TargetBranch}    {pr.Author?.Login}", 95, pr.IsDraft ? "Draft" : pr.State))
                {
                    nav.Go(new(project.Identity, ChatTabKind.Reviews, pr.Id));
                }

                if (ui.RowAction("Start", pr.IsOpen && !jobs.Busy("Review")))
                {
                    jobs.Confirm($"Start review of {project.Name} #{pr.Number}?", () => jobs.Run("Review", async ct =>
                    {
                        await reviews.StartReviewAsync(project.Identity, pr, ct).ConfigureAwait(true);
                        model.Reload();
                    }));
                }

                Gui.Separator();
            }
        }

        if (count != 0)
        {
            return;
        }

        ui.Hint("No matching reviews.");
    }

    private void Detail(ProjectData project, NativePullRequest pr)
    {
        var key = (project.Registration.ProjectStateId, pr.Id, pr.HeadSha);
        var identity = project.Identity;
        if (_target != key)
        {
            _target = key;
            _state = null;
            _diff = null;
            Load();
        }

        ui.Heading($"#{pr.Number}   {pr.Title}");
        ui.Hint($"{pr.SourceBranch}  →  {pr.TargetBranch}   ·   {_state?.ExecutionStatus}");
        if (ui.Action("Reload"))
        {
            Load();
        }

        Gui.SameLine();
        if (ui.Action("Changes"))
        {
            jobs.Run("Review diff", async ct =>
            {
                var data = await reviews.LoadDiffSnapshotAsync(identity, pr, ct).ConfigureAwait(true);
                if (_target != key)
                {
                    return;
                }

                _diff = data;
            });
        }

        Command("Start", ct => reviews.StartReviewAsync(identity, pr, ct));
        Command("Pause", ct => reviews.PauseReviewAsync(identity, pr, ct));
        Command("Cancel", ct => reviews.CancelReviewAsync(identity, pr, ct));
        ui.Markdown("description", pr.Body);
        ui.Hint(_diff?.UnavailableReason);
        foreach (var file in _diff?.Files ?? [])
        {
            if (Gui.CollapsingHeader($"+{file.Insertions}   -{file.Deletions}   {file.Path}"))
            {
                ui.Wrap(file.UnifiedDiff);
            }
        }

        if (_state?.LatestRound is not { } round)
        {
            return;
        }

        ui.Heading($"Round {round.RoundNumber}   ·   {round.Stage}");
        ui.Hint(round.Diagnostic);
        ui.Markdown("summary", round.AiSummary);
        Triage(project, pr, round);

        void Load()
        {
            jobs.Run($"Review {key}", async ct =>
            {
                var result = await reviews.ReadStateAsync(identity, pr, ct).ConfigureAwait(true);
                if (_target != key)
                {
                    return;
                }

                _state = result;
                _findings.Clear();
                _threads.Clear();
                _summary = _state.LatestRound?.TriageSummary ?? "";
                _verdict = _state.LatestRound?.SelectedVerdict ?? ReviewVerdict.Comment;
            });
        }

        void Command(string title, Func<CancellationToken, Task<ReviewWorkspaceState>> action)
        {
            Gui.SameLine();
            if (!ui.Action(title, !jobs.Busy("Review")))
            {
                return;
            }

            jobs.Confirm($"{title} review of {project.Name} #{pr.Number}?", () => jobs.Run("Review", async ct =>
            {
                await action(ct).ConfigureAwait(true);
                model.Reload();
                Load();
            }));
        }
    }

    private void Triage(ProjectData project, NativePullRequest pr, ReviewRound round)
    {
        foreach (var finding in round.Findings)
        {
            using var id = ImGuiRaii.ID(finding.Id);
            var draft = _findings.GetValueOrDefault(finding.Id)
                ?? new(finding.Id, finding.EffectiveBody, finding.IsSelected, finding.IsDismissed);
            var selected = draft.IsSelected;
            var body = draft.Body;
            Gui.Checkbox(finding.Title, ref selected);
            ui.Hint($"{finding.Severity}   {finding.FilePath}   {finding.StartLine}");
            Gui.InputTextMultiline("##body", ref body, 32768, new Vector2(-1, 74 * ui.Scale));
            _findings[finding.Id] = draft with { IsSelected = selected, Body = body, IsDismissed = !selected && draft.IsDismissed, };
        }

        foreach (var thread in round.ThreadEvaluations.Where(t => !t.ResolvedRemotely))
        {
            var resolve = _threads.GetValueOrDefault(thread.ThreadId, thread.SelectedToResolve);
            Gui.Checkbox($"Resolve {thread.ThreadId}", ref resolve);
            _threads[thread.ThreadId] = resolve;
            ui.Wrap(thread.EvidenceSummary);
        }

        Gui.InputTextMultiline("##summary", ref _summary, 32768, new Vector2(-1, 90 * ui.Scale));
        ui.Choice("Verdict", _verdict, Enum.GetValues<ReviewVerdict>(), v => _verdict = v);
        var enabled = !jobs.Busy("Review") && round.Stage == ReviewRoundStage.Triage;
        if (ui.Action("Save triage", enabled))
        {
            var update = new ReviewTriageUpdate(round.RoundNumber, _summary, _verdict, _findings.Values.ToArray(),
                new Dictionary<string, bool>(_threads));
            jobs.Run("Review", ct => reviews.SaveTriageAsync(project.Identity, pr, update, ct));
        }

        Gui.SameLine();
        if (ui.Action("Publish review", enabled))
        {
            var request = new ReviewPublishRequest(round.RoundNumber, round.HeadSha, _summary, _verdict,
                _findings.Values.Where(f => f.IsSelected).ToArray(), _threads.Where(t => t.Value).Select(t => t.Key).ToArray());
            jobs.Confirm($"Publish {_verdict} on {project.Name} #{pr.Number} at {round.HeadSha}?\n"
                + $"{request.SelectedFindings.Count} findings and {request.ThreadIdsToResolve.Count} resolutions.", () =>
                jobs.Run("Review", async ct =>
                {
                    await reviews.PublishAndResolveAsync(project.Identity, pr, request, ct).ConfigureAwait(true);
                    _target = default;
                    model.Reload();
                }));
        }
    }
}