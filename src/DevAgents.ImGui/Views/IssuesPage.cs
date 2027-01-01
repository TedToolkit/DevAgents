// -----------------------------------------------------------------------
// <copyright file="IssuesPage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class IssuesPage(Widgets ui, IManagedIssueService issues, ITaskService tasks, Navigation nav,
    WorkspaceModel model, UiJobs jobs, IWorkspaceService workspace)
{
    private readonly HashSet<(Guid, TaskIssueSelection)> _selection = [];

    private ProjectData[] _rowProjects = [];

    private (ProjectData Project, ObservedIssue Item)[] _rows = [];

    private string _status = "Open";

    private string _label = "All labels";

    private string _assignee = "All assignees";

    private TaskPreparationGranularity _granularity;

    private (Guid, int)? _editing;

    private string _annotation = "";

    private string _guidance = "";

    private int _revision;

    private string _milestone = "All milestones";

    private string _updated = "Any time";

    private WorkspaceSettingsScope? _scope;

    private int _queryRevision;

    public void BeginScope(Location route)
    {
        var project = model.Selected;
        var scope = new WorkspaceSettingsScope(model.Root, route.Group?.Provider, route.Group?.Server,
            route.Group?.GroupPath, project?.Registration.ProjectStateId, project?.Identity);
        if (_scope == scope)
        {
            return;
        }

        _scope = scope;
        _label = "All labels";
        _assignee = "All assignees";
        _status = "Open";
        _updated = "Any time";
        _milestone = "All milestones";
        var version = ++_queryRevision;
        jobs.Run($"Issue filters {version}", async ct =>
        {
            var settings = await workspace.ReadScopeSettingsAsync(scope, ct).ConfigureAwait(true);
            if (version != _queryRevision)
            {
                return;
            }

            var query = settings.Effective.DefaultIssueQuery ?? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;
            if (!query.Contains("assignee:@me", StringComparison.OrdinalIgnoreCase)
                || !model.VisibleProjects().Any(p => model.Account(p).HasValue))
            {
                return;
            }

            _assignee = "@me";
        });
    }

    public void ActiveFilter()
    {
        using var font = ImGuiRaii.Font(Gui.GetFont(), 13 * ui.Scale);
        Token("assignee", ref _assignee, "All assignees");
        Token("label", ref _label, "All labels");
        Token("status", ref _status, "Open");
        Token("milestone", ref _milestone, "All milestones");
        Token("updated", ref _updated, "Any time");

        void Token(string key, ref string value, string initial)
        {
            if (value == initial)
            {
                return;
            }

            var label = value.Length > 18 ? value[..16] + "…" : value;
            var caption = $"{key}:  {label}  ×";
            if (Gui.GetContentRegionAvail().X < Gui.CalcTextSize(caption).X + (248 * ui.Scale))
            {
                return;
            }

            using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(7, 7) * ui.Scale);
            using var bg = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Lerp(ui.Canvas, ui.Muted, 0.07f));
            if (ui.Action(caption))
            {
                value = initial;
                _queryRevision++;
            }

            Gui.SameLine();
        }
    }

    public void Filters(IReadOnlyList<ProjectData> projects)
    {
        var data = projects.SelectMany(p => p.Project.Issues.Issues);
        using var gap = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 5) * ui.Scale);
        Filter(Glyph.Branch, "Status", ref _status, ["Open", "Closed", "All",]);
        Gui.SameLine();
        Filter(Glyph.Tag, "Label", ref _label, data.SelectMany(i => i.Issue.Labels.Select(l => l.Name)).Distinct().Prepend("All labels"));
        Gui.SameLine();
        Filter(Glyph.User, "Assignee", ref _assignee, data.SelectMany(i => i.Issue.Assignees.Select(a => a.Login))
            .Distinct().Prepend("@me").Prepend("All assignees"));
        Gui.SameLine();
        Filter(Glyph.Category, "Milestone", ref _milestone, data.Select(i => i.Issue.Milestone?.Title)
            .OfType<string>().Distinct().Prepend("All milestones"));
        Gui.SameLine();
        Filter(Glyph.Filter, "Updated", ref _updated, ["Any time", "Today", "Last 7 days", "Last 30 days",]);
        Gui.SameLine(Gui.GetWindowWidth() - (48 * ui.Scale));
        if (!ui.IconButton(Glyph.Close, "Clear filters", tint: ui.Muted))
        {
            return;
        }

        _assignee = "All assignees";
        _label = "All labels";
        _milestone = "All milestones";
        _updated = "Any time";
        _status = "Open";
        _queryRevision++;
    }

    private void Filter(Glyph glyph, string label, ref string current, IEnumerable<string> items)
    {
        using var id = ImGuiRaii.ID(label);
        var at = Gui.GetCursorScreenPos();
        var scale = ui.Scale;
        var active = current is not ("Open" or "Any time" or "All labels" or "All milestones" or "All assignees");
        using var background = ImGuiRaii.StyleColor(ImGuiCol.Button, active ? Vector4.Lerp(ui.Panel, ui.Accent, 0.12f) : Vector4.Zero);
        if (Gui.Button("##filter", new Vector2(39, 27) * scale))
        {
            Gui.OpenPopup("Choices");
        }

        ui.Icon(glyph, at + (new Vector2(5, 5) * scale), ui.Accent, 17);
        ui.Icon(Glyph.Down, at + (new Vector2(24, 8) * scale), ui.Accent, 12);
        if (Gui.IsItemHovered())
        {
            Gui.SetTooltip($"{label}   ·   {current}");
        }

        Gui.SetNextWindowSizeConstraints(new Vector2(170, 0) * scale, new Vector2(360, 320) * scale);
        using var popup = ImGuiRaii.Popup("Choices", ImGuiWindowFlags.AlwaysAutoResize);
        if (!popup)
        {
            return;
        }

        ui.Heading(label, 14);
        Gui.Separator();
        foreach (var item in items)
        {
            if (Gui.Selectable(item, item == current))
            {
                current = item;
                _queryRevision++;
            }
        }
    }

    private bool Matches(NativeIssue issue, long? account)
    {
        if (_assignee == "@me" && issue.Assignees.All(a => a.Id != account))
        {
            return false;
        }

        if (_assignee is not ("All assignees" or "@me") && issue.Assignees.All(a => a.Login != _assignee))
        {
            return false;
        }

        if (_milestone != "All milestones" && issue.Milestone?.Title != _milestone)
        {
            return false;
        }

        var since = _updated switch
        {
            "Today" => DateTime.Today,
            "Last 7 days" => DateTime.Today.AddDays(-6),
            "Last 30 days" => DateTime.Today.AddDays(-29),
            _ => DateTime.MinValue,
        };
        return issue.UpdatedAt.LocalDateTime >= since;
    }

    private static bool ContainsText(ProjectData project, NativeIssue issue, string search)
    {
        var labels = string.Join("   ", issue.Labels.Select(l => l.Name));
        var line = $"{project.Name}   #{issue.Number}   {issue.State}   {issue.Author?.Login}   {labels}   {issue.Title}";
        return line.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private string? PreparationLock(ProjectData project, TaskIssueSelection source)
    {
        var id = project.Registration.ProjectStateId;
        if (tasks.PreparationQueue.Items.Any(item => item.Project == project.Identity
            && (item.ProjectStateId is null || item.ProjectStateId == id) && item.Sources?.Contains(source) == true))
        {
            return "Preparation in progress";
        }

        return project.Coverage(source, model.Selected is null);
    }

    public void Draw(IReadOnlyList<ProjectData> projects, Location route, string search)
    {
        var count = 0;
        if (!_rowProjects.SequenceEqual(projects))
        {
            _rowProjects = projects.ToArray();
            _rows = projects.SelectMany(project => project.Project.Issues.Issues.Select(item => (Project: project, Item: item)))
                .OrderByDescending(row => row.Item.Issue.Number).ToArray();
        }

        using var gap = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7, 8) * ui.Scale);
        foreach (var (project, observed) in _rows)
        {
            using var group = ImGuiRaii.ID(project.Registration.ProjectStateId.ToString());
            var account = model.Account(project);
            var issue = observed.Issue;
            if (route.Detail)
            {
                if (issue.Id == route.Item)
                {
                    Detail(project, observed);
                    return;
                }

                continue;
            }

            if ((_status == "Open" && !issue.IsOpen) || (_status == "Closed" && issue.IsOpen)
                || (_label != "All labels" && issue.Labels.All(l => l.Name != _label))
                || !Matches(issue, account)
                || (search.Length > 0 && !ContainsText(project, issue, search)))
            {
                continue;
            }

            count++;
            using var id = ImGuiRaii.ID(issue.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var key = (project.Registration.ProjectStateId, observed.Reference);
            var check = _selection.Contains(key);
            var top = Gui.GetCursorPosY();
            Gui.SetCursorPos(new Vector2(21 * ui.Scale, top + (29 * ui.Scale)));
            if (PreparationLock(project, observed.Reference) is { } reason)
            {
                _selection.Remove(key);
                Gui.Dummy(new Vector2(19 * ui.Scale));
                ui.Icon(Glyph.Lock, Gui.GetItemRectMin(), Vector4.Lerp(ui.Canvas, ui.Muted, 0.6f), 19);
                if (Gui.IsItemHovered())
                {
                    Gui.SetTooltip(reason);
                }
            }
            else if (ui.Check("##select", ref check))
            {
                if (check)
                {
                    _selection.Add(key);
                }
                else
                {
                    _selection.Remove(key);
                }
            }

            Gui.SameLine(56 * ui.Scale);
            Gui.SetCursorPosY(top);
            var local = project.Issue(issue.Id)?.Reference;
            var provider = project.Identity.Provider == RepositoryPlatform.GitLab ? Glyph.GitLab : Glyph.Repository;
            if (ui.IssueRow(issue.Title, project.ShortName, $"{local}", provider, $"#{issue.Number}",
                issue.Author?.Login, string.Join(", ", issue.Assignees.Select(person => person.Login)),
                issue.Milestone?.Title, $"{issue.UpdatedAt.LocalDateTime:g}", issue.IssueType, issue.IssueTypeColor,
                issue.Labels.Select(label => (label.Name, label.Color))))
            {
                nav.Go(new(project.Identity, ChatTabKind.Issues, issue.Id));
            }

            using var separator = ImGuiRaii.StyleColor(ImGuiCol.Separator, Vector4.Lerp(ui.Canvas, ui.Muted, 0.09f));
            Gui.Separator();
        }

        foreach (var project in projects)
        {
            ui.Hint(project.Project.Issues.Diagnostic);
        }

        if (count != 0)
        {
            return;
        }

        ui.Hint("No matching issues.");
    }

    public void SelectionBar(IReadOnlyList<ProjectData> projects)
    {
        if (_selection.Count == 0)
        {
            SelectionControls(null, [], false);
            return;
        }

        var selected = projects.SelectMany(project => project.Project.Issues.Issues
            .Where(i => _selection.Contains((project.Registration.ProjectStateId, i.Reference))
                && PreparationLock(project, i.Reference) is null)
            .Select(i => (Project: project, i.Reference))).ToArray();
        var first = selected.FirstOrDefault().Project;
        SelectionControls(first, selected.Where(s => s.Project == first).Select(s => s.Reference).ToArray(),
            selected.Any(s => s.Project != first));
    }

    private void SelectionControls(ProjectData? first, TaskIssueSelection[] selected, bool multiple)
    {
        Gui.SetCursorPosY(Gui.GetCursorPosY() + (4 * ui.Scale));
        using var pad = ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(13, 9) * ui.Scale);
        Gui.SetCursorPosX(Math.Max(0, Gui.GetWindowWidth() - ((multiple ? 420 : 365) * ui.Scale)));
        using var small = ImGuiRaii.Font(Gui.GetFont(), 13 * ui.Scale);
        Gui.AlignTextToFramePadding();
        ui.Hint($"{selected.Length} selected");
        Gui.SameLine();
        Gui.SetNextItemWidth(128 * ui.Scale);
        ui.Choice("##group", _granularity, Enum.GetValues<TaskPreparationGranularity>(), value => _granularity = value);
        Gui.SameLine();
        using var id = ImGuiRaii.ID("prepare");
        var label = first is not null && multiple ? $"Prepare {first.ShortName}" : "Prepare only";
        using var disabled = ImGuiRaii.Disabled(first is null || jobs.Busy("Prepare"));
        using var primary = ImGuiRaii.StyleColor(ImGuiCol.Button, ui.Accent);
        using var hover = ImGuiRaii.StyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(ui.Accent, Widgets.Color(0), 0.12f));
        using var ink = ImGuiRaii.StyleColor(ImGuiCol.Text, Vector4.One);
        if (Gui.Button(label, new Vector2((multiple ? 166 : 110) * ui.Scale, 32 * ui.Scale)) && first is not null)
        {
            Prepare(first, selected);
        }

        Gui.SameLine(0, ui.Scale);
        var at = Gui.GetCursorScreenPos();
        if (Gui.Button("##options", new Vector2(32 * ui.Scale)))
        {
            Gui.OpenPopup("Preparation");
        }

        ui.Icon(Glyph.Down, at + (new Vector2(9) * ui.Scale), Vector4.One, 14);
        using var text = ImGuiRaii.StyleColor(ImGuiCol.Text, Gui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        using var popup = ImGuiRaii.Popup("Preparation");
        if (!popup || first is null || !Gui.Selectable("Prepare and queue"))
        {
            return;
        }

        Prepare(first, selected, true);
    }

    private void Prepare(ProjectData project, TaskIssueSelection[] items, bool queue = false)
    {
        var action = queue ? "Prepare and queue" : "Prepare";
        var root = model.Root!;
        jobs.Confirm($"{action} {items.Length} issue(s) in {project.Name}?", () => jobs.Run("Prepare", async ct =>
        {
            await tasks.PrepareGroupedInWorkspaceAsync(root, project.Registration.ProjectStateId, project.Identity,
                items, queue, _granularity, ct).ConfigureAwait(true);
            foreach (var item in items)
            {
                _selection.Remove((project.Registration.ProjectStateId, item));
            }

            model.Reload();
        }));
    }

    private void Detail(ProjectData project, ObservedIssue observed)
    {
        var issue = observed.Issue;
        ui.Heading($"#{issue.Number}   {issue.Title}");
        ui.Hint($"{issue.State}   {issue.Author?.Login}   {issue.UpdatedAt.LocalDateTime:g}");
        if (ui.Action("Copy URL"))
        {
            Gui.SetClipboardText(issue.Url.AbsoluteUri);
        }

        Gui.SameLine();
        if (ui.Action("Prepare task", !jobs.Busy("Prepare")))
        {
            Prepare(project, [observed.Reference,]);
        }

        ui.Markdown("body", issue.Body);
        if (project.Issue(issue.Id) is not { } managed)
        {
            return;
        }

        var key = (project.Registration.ProjectStateId, managed.Id);
        if (_editing != key)
        {
            _editing = key;
            _annotation = managed.CurrentAnnotation?.Markdown ?? "";
            _revision = managed.CurrentAnnotation?.Revision ?? 0;
            _guidance = "";
        }

        Gui.Separator();
        ui.Heading("Annotations");
        Gui.InputTextMultiline("##annotation", ref _annotation, 32768, new Vector2(-1, 86 * ui.Scale));
        if (ui.Action("Save notes", !jobs.Busy("Annotations")))
        {
            var text = _annotation;
            jobs.Run("Annotations", async ct =>
            {
                var saved = await issues.SaveAnnotationAsync(project.Identity, managed.Id, _revision, text, ct,
                    managed.CurrentAnnotation?.Comments).ConfigureAwait(true);
                if (_editing == key)
                {
                    _revision = saved.CurrentAnnotation?.Revision ?? 0;
                }

                model.Reload();
            });
        }

        ui.Heading($"Definition   ·   {managed.AnalysisState}");
        Gui.InputTextWithHint("##guidance", "Optional guidance", ref _guidance, 4096);
        Gui.SameLine();
        if (ui.Action("Analyze", !jobs.Busy("Analyze")))
        {
            jobs.Run("Analyze", async ct =>
            {
                await issues.AnalyzeAsync(project.Identity, managed.Id, _guidance, ct).ConfigureAwait(true);
                model.Reload();
            });
        }

        ui.Hint(managed.Diagnostic);
        if (managed.Current is not { } definition)
        {
            return;
        }

        ui.Markdown("objective", definition.Objective);
        ui.Wrap(definition.Background);
        foreach (var line in definition.Scope.Concat(definition.Constraints).Concat(definition.OpenQuestions))
        {
            ui.Wrap("• " + line);
        }
    }
}