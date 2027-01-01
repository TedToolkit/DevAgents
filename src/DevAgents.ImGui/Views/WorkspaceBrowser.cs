// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowser.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class WorkspaceBrowser(Widgets ui, Navigation nav, WorkspaceModel model, IWorkspaceService workspace, DesktopWindow window,
    UiJobs jobs, IssuesPage issues, TasksPage tasks, ReviewsPage reviews, ProjectSettings settings)
{
    private string _search = "";

    private string _path = "";

    private string _recent = "";

    public void Draw()
    {
        var route = nav.Current;
        if (route.Home || model.Root is null)
        {
            Welcome();
            return;
        }

        var project = model.Selected;
        var projects = model.VisibleProjects();
        ui.Logo(window.Logo, 30);
        Gui.SameLine(0, 11 * ui.Scale);
        Gui.SetCursorPosY(Gui.GetCursorPosY() + (3 * ui.Scale));
        ui.Heading(project?.Name ?? route.Group?.GroupPath ?? "DevAgents", 24);
        if (project is not null)
        {
            ui.Hint(project.Project.Presentation?.Description ?? project.Registration.CheckoutPath);
            ui.Hint(project.Project.Diagnostic);
        }

        Gui.Dummy(new Vector2(0, 8 * ui.Scale));
        foreach (var tab in Enum.GetValues<ChatTabKind>())
        {
            if (tab == ChatTabKind.Setup && project is null)
            {
                continue;
            }

            if (tab != ChatTabKind.Issues)
            {
                Gui.SameLine();
            }

            int? count = tab switch
            {
                ChatTabKind.Issues => projects.Sum(p => p.Project.Issues.Issues.Count(i => i.Issue.IsOpen)),
                ChatTabKind.Tasks => projects.Sum(p => p.Tasks?.Tasks.Count(i => !i.Task.IsArchived) ?? 0),
                ChatTabKind.Reviews => projects.Sum(p => p.Project.Reviews?.Reviews.Count(r => r.PullRequest.IsOpen) ?? 0),
                _ => null,
            };
            if (ui.Tab(tab.ToString(), tab == route.Tab, count))
            {
                nav.Go(route.List with { Tab = tab, });
                _search = "";
            }
        }

        Gui.SetCursorPosY(Gui.GetCursorPosY() + (4 * ui.Scale));
        if (route.Detail)
        {
            if (ui.IconButton(Glyph.Back, $"Back to {route.Tab}"))
            {
                nav.Go(route.List);
            }
        }
        else if (route.Tab is ChatTabKind.Issues or ChatTabKind.Tasks or ChatTabKind.Reviews)
        {
            using var surface = ImGuiRaii.StyleColor(ImGuiCol.ChildBg, ui.Panel);
            using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(9, 8) * ui.Scale);
            using var rounding = ImGuiRaii.StyleVar(ImGuiStyleVar.ChildRounding, 13 * ui.Scale);
            using var filter = ImGuiRaii.Child("Query", new Vector2(0, 89 * ui.Scale), ImGuiChildFlags.Borders,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            if (route.Tab == ChatTabKind.Issues)
            {
                issues.BeginScope(route);
                issues.ActiveFilter();
            }

            var showTools = _search.Length > 0 || Gui.IsWindowHovered() || Gui.GetIO().NavVisible;
            ui.Search("query", $"Search {route.Tab} or add filters", ref _search, 74);
            var refresh = false;
            if (showTools)
            {
                Gui.SameLine();
                if (ui.IconButton(Glyph.Close, "Clear search", _search.Length > 0, ui.Muted))
                {
                    _search = "";
                }

                Gui.SameLine();
                refresh = ui.IconButton(Glyph.Refresh, "Refresh (F5)", !jobs.Busy("Refresh"));
            }

            Gui.SetCursorPosY(Gui.GetCursorPosY() + (6 * ui.Scale));
            if (route.Tab == ChatTabKind.Issues)
            {
                issues.Filters(projects);
            }
            else if (route.Tab == ChatTabKind.Tasks)
            {
                tasks.Filters();
            }
            else
            {
                reviews.Filters();
            }

            if (refresh || Gui.IsKeyPressed(ImGuiKey.F5))
            {
                jobs.Run("Refresh", async ct =>
                {
                    foreach (var item in projects)
                    {
                        await workspace.RefreshAsync(item.Identity, ct).ConfigureAwait(true);
                    }

                    model.Reload();
                });
            }
        }

        var selection = route.Tab == ChatTabKind.Issues && !route.Detail;
        using (var content = ImGuiRaii.Child($"page-{route.GetHashCode()}", new Vector2(0, selection ? -46 * ui.Scale : 0)))
        {
            if (content)
            {
                Page(projects, project, route);
            }
        }

        if (!selection)
        {
            return;
        }

        issues.SelectionBar(projects);
    }

    private void Page(IReadOnlyList<ProjectData> projects, ProjectData? project, Location route)
    {
        using var input = ImGuiRaii.StyleColor(ImGuiCol.FrameBg, ui.Panel);
        switch (route.Tab)
        {
            case ChatTabKind.Issues:
                issues.Draw(projects, route, _search);
                break;

            case ChatTabKind.Tasks:
                tasks.Draw(projects, route, _search);
                break;

            case ChatTabKind.Reviews:
                reviews.Draw(projects, route, _search);
                break;

            case ChatTabKind.Settings:
            case ChatTabKind.Setup:
                settings.Draw(project, route);
                break;
        }
    }

    public void ShowList(ChatTabKind tab)
    {
        _search = "";
        nav.Go(nav.Current.List with { Tab = tab, Home = false, });
    }

    public void Browse()
    {
        jobs.Run("Choose folder", async ct =>
        {
            var result = await window.PickPathAsync(true, ct).ConfigureAwait(true);
            if (result is null)
            {
                return;
            }

            model.Open(result);
        });
    }

    private void Welcome()
    {
        var available = Gui.GetContentRegionAvail();
        var width = Math.Min(available.X, 550 * ui.Scale);
        Gui.SetCursorPosX(Gui.GetCursorPosX() + ((available.X - width) / 2));
        Gui.SetCursorPosY(Gui.GetCursorPosY() + Math.Max(0, (available.Y - (450 * ui.Scale)) / 2));
        using var home = ImGuiRaii.Child("Recent", new Vector2(width, 0), ImGuiChildFlags.Borders);
        if (!home)
        {
            return;
        }

        ui.Heading("Open workspace", 22);
        Gui.SetNextItemWidth(-162 * ui.Scale);
        Gui.InputTextWithHint("##workspace", "Workspace folder", ref _path, 4096);
        Gui.SameLine();
        if (ui.Action("Browse"))
        {
            Browse();
        }

        Gui.SameLine();
        if (ui.Action("Open", !jobs.Busy("Workspace") && _path.Trim().Length > 0, true))
        {
            model.Open(_path.Trim().Trim('"'));
        }

        if (model.Root is not null && ui.Action("Return to workspace"))
        {
            nav.Go(new());
        }

        Gui.Separator();
        ui.Heading("Recent workspaces", 22);
        Gui.SetNextItemWidth(-1);
        Gui.InputTextWithHint("##recent", "Search recent workspaces", ref _recent, 512);
        foreach (var item in model.Recent.Where(r => (r.Path + r.Name).Contains(_recent, StringComparison.OrdinalIgnoreCase)))
        {
            using var id = ImGuiRaii.ID(item.Path);
            if (ui.Action(item.Name, item.Available && !jobs.Busy("Workspace")))
            {
                model.Open(item.Path);
            }

            Gui.SameLine();
            if (Gui.SmallButton("Forget"))
            {
                jobs.Confirm($"Forget {item.Path}?", () => jobs.Run("Forget", async ct =>
                {
                    await workspace.ForgetRecentWorkspaceAsync(item.Path, ct).ConfigureAwait(true);
                    model.ReadRecent();
                }));
            }

            ui.Hint(item.Path);
        }
    }
}