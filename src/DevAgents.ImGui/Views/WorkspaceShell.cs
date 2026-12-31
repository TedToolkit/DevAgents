// -----------------------------------------------------------------------
// <copyright file="WorkspaceShell.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class WorkspaceShell(Widgets ui, UiJobs jobs, DesktopWindow window, WorkspaceModel model,
    Navigation nav, WorkspaceBrowser browser, ChatPane chat, Preferences preferences, IAppearanceService appearance,
    IAgentActivityService activity, WorkSummary summary, WorkspaceFooter footer, SdlWindowChrome chrome)
{
    private readonly HashSet<AggregateChatScope> _collapsed = [];

    private string _filter = "";

    private bool _searchRequested;

    private bool _workspaceCollapsed;

    private bool _navigation = true;

    private bool _showChat = true;

    private float _left = 270;

    private float _right = 390;

    private (bool, AppearancePalette)? _theme;

    public string? Panel { get; set; }

    public void Draw()
    {
        model.Update();
        summary.Update();
        ApplyTheme();
        var io = Gui.GetIO();
        var scale = ui.Scale;
        Gui.SetNextWindowPos(Vector2.Zero);
        Gui.SetNextWindowSize(io.DisplaySize);
        using var rounding = ImGuiRaii.StyleVar(ImGuiStyleVar.ChildRounding, 0);
        using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        using var gaps = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        using var root = ImGuiRaii.Window("DevAgents", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus);
        if (!root)
        {
            return;
        }

        Shortcuts(io);
        using (var bar = ImGuiRaii.Child("Toolbar", new Vector2(0, SdlWindowChrome.HEIGHT * scale), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (bar)
            {
                Toolbar();
            }
        }

#if DEBUG
        using (ImGuiRaii.StyleColor(ImGuiCol.ChildBg, Widgets.Color(0xfff0d3)))
        using (ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 12) * scale))
        using (var debug = ImGuiRaii.Child("Mode", new Vector2(0, 40 * scale), ImGuiChildFlags.AlwaysUseWindowPadding))
        {
            if (debug)
            {
                using var text = ImGuiRaii.StyleColor(ImGuiCol.Text, Widgets.Color(0x804000));
                ui.Icon(Glyph.Alert, Gui.GetCursorScreenPos(), Widgets.Color(0xa05000), 18);
                Gui.SetCursorPosX(42 * scale);
                ui.Heading("Debug", 14);
            }
        }
#endif
        using var panels = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 28) * scale);
        var height = Math.Max(180 * scale, Gui.GetContentRegionAvail().Y - (35 * scale));
        var width = Gui.GetContentRegionAvail().X / scale;
        var side = _navigation && !chat.Expanded && width >= 980;
        var hasChat = chat.Expanded || (_showChat && width >= 740);
        var chatWidth = hasChat ? Math.Min(_right, width - (side ? 655 : 455)) : 0;
        var navWidth = Math.Min(_left, width - chatWidth - 480);
        using var items = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7, 8) * scale);
        if (side)
        {
            using (ImGuiRaii.StyleColor(ImGuiCol.ChildBg, ui.Rail))
            using (ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(11, 16) * scale))
            using (var pane = ImGuiRaii.Child("Navigation", new Vector2(navWidth * scale, height), ImGuiChildFlags.Borders))
            {
                if (pane)
                {
                    NavigationTree();
                }
            }

            Splitter("left", height, ref _left, 185, 420, 1);
        }

        if (!chat.Expanded)
        {
            var middle = Gui.GetContentRegionAvail().X - (hasChat ? (chatWidth + 5) * scale : 0);
            using (ImGuiRaii.StyleColor(ImGuiCol.ChildBg, ui.Canvas))
            using (ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 13) * scale))
            using (var pane = ImGuiRaii.Child("Workspace", new Vector2(middle, height), ImGuiChildFlags.AlwaysUseWindowPadding))
            {
                if (pane)
                {
                    Gui.SetCursorPosY(Gui.GetCursorPosY() + (15 * scale));
                    browser.Draw();
                }
            }

            if (hasChat)
            {
                Splitter("right", height, ref _right, 360, 860, -1);
            }
        }

        if (hasChat)
        {
            using var chatPadding = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(20, 24) * scale);
            using var pane = ImGuiRaii.Child("Chat", new Vector2(0, height), ImGuiChildFlags.Borders);
            if (pane)
            {
                chat.Draw();
            }
        }

        footer.Draw(hasChat);
        if (footer.ShowChat)
        {
            _showChat = true;
            chat.Expanded = false;
        }

        if (footer.ShowSettings)
        {
            Panel = "Settings";
        }

        Overlay();
        if (!chrome.Integrated || chrome.Maximized)
        {
            return;
        }

        Gui.GetForegroundDrawList().AddRect(Vector2.Zero, io.DisplaySize, Gui.GetColorU32(ImGuiCol.Border));
    }

    private void ApplyTheme()
    {
        var preference = appearance.State.Preference;
        var dark = preference.Theme == AppearanceTheme.Dark || (preference.Theme == AppearanceTheme.System && window.Dark);
        if (_theme == (dark, preference.Palette))
        {
            return;
        }

        _theme = (dark, preference.Palette);
        ui.Theme(dark, preference.Palette switch
        {
            AppearancePalette.Catppuccin => 0x8056bd,
            AppearancePalette.Nord => 0x367c92,
            AppearancePalette.Neutral => 0x566372,
            AppearancePalette.WarmPaper => 0x9d5832,
            AppearancePalette.TokyoNight => 0x565bc8,
            _ => 0x235bdb,
        });
    }

    private void Shortcuts(ImGuiIOPtr io)
    {
        if (footer.IsOpen || Panel is not null || jobs.Question is not null || jobs.Error is not null)
        {
            return;
        }

        if (Gui.IsKeyPressed(ImGuiKey.Escape))
        {
            if (chat.CloseReader())
            {
                return;
            }

            if (chat.Expanded)
            {
                chat.Expanded = false;
            }
            else if (nav.Current.Detail)
            {
                nav.Go(nav.Current.List);
            }
        }

        if (io.KeyAlt && Gui.IsKeyPressed(ImGuiKey.LeftArrow))
        {
            nav.Back();
        }

        if (io.KeyAlt && Gui.IsKeyPressed(ImGuiKey.RightArrow))
        {
            nav.Forward();
        }

        if (io.KeyCtrl && Gui.IsKeyPressed(ImGuiKey.K))
        {
            _searchRequested = true;
            _navigation = true;
            chat.Expanded = false;
        }

        if (io.KeyCtrl && Gui.IsKeyPressed(ImGuiKey.B))
        {
            _navigation = !_navigation;
        }

        if (io.KeyCtrl && Gui.IsKeyPressed(ImGuiKey.J))
        {
            _showChat = !_showChat;
            chat.Expanded = false;
        }

        if (io.KeyCtrl && Gui.IsKeyPressed(ImGuiKey.O))
        {
            browser.Browse();
            chat.Expanded = false;
        }

        if (!(io.KeyCtrl && Gui.IsKeyPressed(ImGuiKey.Comma)))
        {
            return;
        }

        Panel = "Settings";
    }

    private void Toolbar()
    {
        Gui.SetCursorPos(new Vector2(16, 8) * ui.Scale);
        using var compact = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(3, 0) * ui.Scale);
        using var flat = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Zero);
        if (ui.IconButton(Glyph.Menu, "Toggle navigation (Ctrl+B)"))
        {
            _navigation = !_navigation;
        }

        Gui.SameLine();
        if (ui.IconButton(Glyph.Back, "Back (Alt+Left)", nav.CanBack, ui.Muted))
        {
            nav.Back();
        }

        Gui.SameLine();
        if (ui.IconButton(Glyph.Forward, "Forward (Alt+Right)", nav.CanForward, ui.Muted))
        {
            nav.Forward();
        }

        Gui.SameLine();
        Gui.SetCursorPosY(11 * ui.Scale);
        ui.Logo(window.Logo, 22);
        if (Gui.IsItemClicked())
        {
            nav.Go(new(Home: true));
        }

        if (model.Root is not null && (model.Selected is not null || nav.Current.Group is not null || nav.Current.Home))
        {
            Gui.SameLine();
            Gui.SetCursorPosY(8 * ui.Scale);
            var name = model.Title;
            if (ui.Action(name.Length > 30 ? name[..28] + "..." : name))
            {
                nav.Go(new());
            }
        }

        if (model.Selected is { } project && Gui.GetContentRegionAvail().X > 640 * ui.Scale)
        {
            Gui.SameLine();
            var text = project.Name.Split('/')[^1];
            if (ui.Action(text.Length > 26 ? text[..24] + "..." : text))
            {
                nav.Go(new(project.Identity));
            }
        }

        var actions = Gui.GetWindowWidth() - chrome.ControlsWidth - (83 * ui.Scale);
        chrome.Layout(Gui.GetIO().DisplaySize, Gui.GetItemRectMax().X + (5 * ui.Scale), actions);
        Gui.SameLine(actions);
        Gui.SetCursorPosY(8 * ui.Scale);
        if (ui.IconButton(Glyph.Activity, $"Activity ({activity.State.Messages.Count(m => !m.IsRead)} unread)",
            tint: Widgets.Color(0xd54546)))
        {
            footer.Open("Activity");
        }

        Gui.SameLine();
        if (ui.IconButton(Glyph.Settings, "Settings (Ctrl+,)"))
        {
            Panel = "Settings";
        }

        Gui.SameLine();
        if (ui.IconButton(_showChat ? Glyph.ChatActive : Glyph.ChatInactive, "Toggle Chat (Ctrl+J)",
            tint: _showChat ? Widgets.Color(0x7964df) : ui.Muted))
        {
            chat.Expanded = false;
            _showChat = !_showChat;
        }

        ui.WindowButtons(chrome, window);
    }

    private void Splitter(string id, float height, ref float value, float min, float max, int direction)
    {
        Gui.SameLine(0, 0);
        Gui.InvisibleButton(id, new Vector2(5 * ui.Scale, height));
        if (Gui.IsItemHovered() || Gui.IsItemActive())
        {
            Gui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
        }

        if (Gui.IsItemActive())
        {
            value = Math.Clamp(value + (direction * Gui.GetIO().MouseDelta.X / ui.Scale), min, max);
        }

        Gui.SameLine(0, 0);
    }

    private void NavigationTree()
    {
        if (_searchRequested)
        {
            _searchRequested = false;
            Gui.SetKeyboardFocusHere();
        }

        using var spacing = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7, 7) * ui.Scale);
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.FrameBg, ui.Panel);
        using var header = ImGuiRaii.StyleColor(ImGuiCol.Header, Vector4.Lerp(ui.Rail, ui.Accent, 0.08f));
        using (ImGuiRaii.Font(Gui.GetFont(), 14 * ui.Scale))
        {
            ui.Search("workspace", "Search workspaces", ref _filter, 30, true, "Ctrl+K");
        }

        Gui.SameLine();
        Gui.SetCursorPosY(Gui.GetCursorPosY() + (7 * ui.Scale));
        if (ui.IconButton(Glyph.OpenFolder, "Open workspace (Ctrl+O)", tint: Widgets.Color(0xd67114)))
        {
            browser.Browse();
        }

        if (model.Root is not null)
        {
            Gui.SetCursorPosY(Gui.GetCursorPosY() + (6 * ui.Scale));
            if (ui.IconButton(_workspaceCollapsed ? Glyph.Chevron : Glyph.Down, "Toggle workspace", tint: ui.Muted))
            {
                _workspaceCollapsed = !_workspaceCollapsed;
            }

            Gui.SameLine(35 * ui.Scale);
            if (ui.TreeItem(model.Title, -1, Glyph.Folder, false, true))
            {
                nav.Go(new());
            }

            WorkspaceMenu();
            if (!_workspaceCollapsed || _filter.Length > 0)
            {
                ProjectGroups();
            }
        }

        foreach (var recent in model.Recent.Where(r => r.Available && r.Path != model.Root))
        {
            if (Gui.Selectable(recent.Name + "##" + recent.Path))
            {
                model.Open(recent.Path);
            }
        }
    }

    private void WorkspaceMenu()
    {
        if (Gui.IsItemClicked(ImGuiMouseButton.Right))
        {
            Gui.OpenPopup("Workspace actions");
        }

        using var menu = ImGuiRaii.Popup("Workspace actions");
        if (!menu || !Gui.Selectable("Close workspace"))
        {
            return;
        }

        jobs.Confirm($"Close {model.Title}?", () => model.Open(null));
    }

    private void ProjectGroups()
    {
        foreach (var group in model.Projects.Where(p => p.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase))
            .GroupBy(model.GroupFor))
        {
            using var groupId = ImGuiRaii.ID(group.Key.ToString());
            var icon = group.Key.Provider == RepositoryPlatform.GitLab ? Glyph.GitLab : Glyph.Repository;
            var expanded = _filter.Length > 0 || !_collapsed.Contains(group.Key);
            Gui.SetCursorPosX(28 * ui.Scale);
            if (ui.IconButton(expanded ? Glyph.Down : Glyph.Chevron, "Toggle group", tint: ui.Muted))
            {
                if (expanded)
                {
                    _collapsed.Add(group.Key);
                }
                else
                {
                    _collapsed.Remove(group.Key);
                }
            }

            Gui.SameLine(51 * ui.Scale);
            if (ui.TreeItem(group.Key.GroupPath ?? group.Key.Server ?? "Projects", -1, icon,
                nav.Current.Group == group.Key, true))
            {
                nav.Go(new(Group: group.Key));
            }

            if (!expanded)
            {
                continue;
            }

            foreach (var project in group)
            {
                using var id = ImGuiRaii.ID(project.Registration.ProjectStateId.ToString());
                if (ui.TreeItem(project.ShortName, 2, icon, model.Selected == project))
                {
                    nav.Go(new(project.Identity));
                }
            }
        }
    }

    private void Overlay()
    {
        if (Panel is null && jobs.Question is null && jobs.Error is null)
        {
            return;
        }

        const string name = "DevAgents##Overlay";
        Gui.OpenPopup(name);
        var size = Gui.GetIO().DisplaySize;
        var dialog = jobs.Question is not null || jobs.Error is not null;
        Gui.SetNextWindowSize(Vector2.Min(new Vector2(dialog ? 530 : 740, dialog ? 235 : 720) * ui.Scale, size * 0.9f));
        Gui.SetNextWindowPos(size / 2, ImGuiCond.Always, new Vector2(0.5f));
        if (!Gui.BeginPopupModal(name, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize))
        {
            return;
        }

        try
        {
            var escape = Gui.IsKeyPressed(ImGuiKey.Escape);
            if (jobs.Question is { } question)
            {
                ui.Heading("Confirm");
                ui.Wrap(question);
                if (ui.Action("Cancel") || escape)
                {
                    jobs.Answer(false);
                }

                Gui.SameLine();
                if (ui.Action("Confirm", true, true))
                {
                    jobs.Answer(true);
                }
            }
            else if (jobs.Error is { } error)
            {
                ui.Heading("Unable to complete action");
                ui.Wrap(error);
                if (ui.Action("Dismiss") || escape)
                {
                    jobs.Error = null;
                }
            }
            else
            {
                if (ui.IconButton(Glyph.Close, "Close (Esc)") || escape)
                {
                    Panel = null;
                }

                Gui.SameLine();
                ui.Heading(Panel ?? "");
                Gui.Separator();
                using var body = ImGuiRaii.Child("Content", Vector2.Zero);
                if (!body)
                {
                    return;
                }

                if (Panel == "Settings")
                {
                    preferences.Draw();
                }
            }

            if (Panel is null && jobs.Question is null && jobs.Error is null)
            {
                Gui.CloseCurrentPopup();
            }
        }
        finally
        {
            Gui.EndPopup();
        }
    }
}