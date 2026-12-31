// -----------------------------------------------------------------------
// <copyright file="ProjectPlanner.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class ProjectPlanner(Widgets ui, UiJobs jobs, IChatService chat, WorkspaceModel workspace)
{
    private ProjectLocations? _locations;

    private Conversation? _active;

    private ProviderConnection? _account;

    private string _root = "";

    private string _group = "";

    private string _name = "";

    private string _path = "";

    private string _branch = "main";

    private bool _privateProject = true;

    private int _generation;

    public void Draw(Conversation session)
    {
        if (_active != session)
        {
            _active = session;
            _locations = null;
            _account = null;
            _root = "";
            _group = "";
            _name = "";
            _path = "";
            jobs.Run($"Destinations {++_generation}", async ct =>
            {
                var result = await chat.GetProjectLocationsAsync(session.Scope!, ct).ConfigureAwait(true);
                if (_active != session)
                {
                    return;
                }

                _locations = result;
                if (result.Roots.Count > 0)
                {
                    _root = result.Roots[0];
                }

                if (result.Accounts.Count == 0)
                {
                    return;
                }

                _account = result.Accounts[0];
                _group = _account.LastKnownLogin;
            });
        }

        if (_locations is null || _account is null || _root.Length == 0)
        {
            ui.Hint(_locations is null ? "Reading locations..." : "Open a workspace and connect an account in Settings.");
            session.Destination = null;
            return;
        }

        var scale = ui.Scale;
        var width = Gui.GetContentRegionAvail().X;
        using var font = ImGuiRaii.Font(Gui.GetFont(), 13 * scale);
        using var space = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 7) * scale);
        using var background = ImGuiRaii.StyleColor(ImGuiCol.FrameBg, ui.Rail);
        using var border = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameBorderSize, scale);
        using var pad = ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(9, 9) * scale);
        Gui.AlignTextToFramePadding();
        ui.Hint("Workspace");
        Gui.SameLine();
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(_root));
        Gui.SetNextItemWidth(-1);
        using (var roots = ImGuiRaii.Combo("##workspace", name.Length > 0 ? name : _root, ImGuiComboFlags.NoArrowButton))
        {
            if (roots)
            {
                foreach (var root in _locations.Roots)
                {
                    if (Gui.Selectable(root, _root == root))
                    {
                        _root = root;
                    }
                }
            }
            else
            {
                ui.Icon(Glyph.Down, Gui.GetItemRectMax() - (new Vector2(23, 23) * scale), ui.Muted, 15);
                if (Gui.IsItemHovered())
                {
                    Gui.SetTooltip(_root);
                }
            }
        }

        var left = Gui.GetCursorPosX();
        var split = MathF.Round(width * 0.58f);
        ui.Hint("Project");
        Gui.SameLine(left + split);
        ui.Hint("Branch");
        Field("Project", "Repository name", ref _name, 256, split - (8 * scale), Glyph.Project, ui.Accent);
        Gui.SameLine(left + split);
        Field("Branch", "main", ref _branch, 256, -1, Glyph.Branch, Widgets.Color(0x168599));
        Field("Folder", _name.Length > 0 ? _name : "Local folder", ref _path, 1024, -1, Glyph.Folder, Widgets.Color(0xd67114));
        var start = Gui.GetCursorScreenPos();
        var button = width - (122 * scale);
        Gui.SetCursorPosX(left + button);
        GitOptions(_locations);
        session.Destination = string.IsNullOrWhiteSpace(_name) || string.IsNullOrWhiteSpace(_group)
            ? null : new(_account, _root, _group, _name, _privateProject, _branch, string.IsNullOrWhiteSpace(_path) ? _name : _path);

        var remote = session.Destination?.FullName ?? $"{_group}/…";
        var path = session.Destination?.Checkout ?? _root;
        var draw = Gui.GetWindowDrawList();
        draw.PushClipRect(start, start + new Vector2(button - (8 * scale), 35 * scale), true);
        ui.Icon(_account.Provider == RepositoryPlatform.GitLab ? Glyph.GitLab : Glyph.Repository, start, ui.Muted, 15);
        draw.AddText(start + (new Vector2(20, 0) * scale), Gui.GetColorU32(ui.Muted), remote);
        draw.AddText(start + (new Vector2(0, 17) * scale), Gui.GetColorU32(ui.Muted),
            Path.GetFileName(Path.TrimEndingDirectorySeparator(path)));
        draw.PopClipRect();
        if (!Gui.IsMouseHoveringRect(start, start + new Vector2(button - (8 * scale), 35 * scale)))
        {
            return;
        }

        Gui.SetTooltip($"{session.Destination?.Remote ?? remote}\n{path}");
    }

    private void Field(string label, string hint, ref string text, uint limit, float width, Glyph glyph, Vector4 tint)
    {
        using var pad = ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(26, 9) * ui.Scale);
        Gui.SetNextItemWidth(width);
        Gui.InputTextWithHint($"##{label}", hint, ref text, limit);
        ui.Icon(glyph, Gui.GetItemRectMin() + (new Vector2(7, 8) * ui.Scale), tint, 15);
        if (!Gui.IsItemHovered())
        {
            return;
        }

        Gui.SetTooltip(text.Length > 0 ? $"{label} · {text}" : label);
    }

    private void GitOptions(ProjectLocations locations)
    {
        var scale = ui.Scale;
        var at = Gui.GetCursorScreenPos();
        using (ImGuiRaii.StyleColor(ImGuiCol.Button, ui.Rail))
        {
            if (Gui.Button("##git", new Vector2(121, 32) * scale))
            {
                Gui.OpenPopup("Git settings");
            }
        }

        ui.Icon(_privateProject ? Glyph.Lock : Glyph.Branch, at + (new Vector2(7, 8) * scale), ui.Muted);
        var caption = _privateProject ? "Git · Private" : "Git · Public";
        Gui.GetWindowDrawList().AddText(at + (new Vector2(24, 9) * scale), Gui.GetColorU32(ImGuiCol.Text), caption);
        ui.Icon(Glyph.Down, at + (new Vector2(102, 8) * scale), ui.Muted);
        using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14) * scale);
        using var popup = ImGuiRaii.Popup("Git settings");
        if (!popup)
        {
            return;
        }

        ui.Hint("Account");
        Gui.SetNextItemWidth(253 * scale);
        using (var combo = ImGuiRaii.Combo("##account", _account!.LastKnownLogin))
        {
            if (combo)
            {
                foreach (var item in locations.Accounts)
                {
                    if (Gui.Selectable($"{item.LastKnownLogin}   {item.ApiBaseUri.Host}##{item.Id}", item == _account))
                    {
                        _account = item;
                        _group = item.LastKnownLogin;
                    }
                }
            }
        }

        ui.Hint("Owner");
        Field("Owner", "User or organization", ref _group, 512, 253 * scale, Glyph.Account, ui.Muted);
        ui.Check("Private repository", ref _privateProject);
    }

    public void Review(Conversation session, ChatMessage message)
    {
        if (message.LaunchPlan is not { Published: false, } plan || session.Scope is not { } scope)
        {
            return;
        }

        foreach (var file in plan.Files)
        {
            if (Gui.CollapsingHeader(file.Key))
            {
                ui.Wrap(file.Value);
            }
        }

        if (!ui.Action("Create project", !jobs.Busy("Chat")))
        {
            return;
        }

        var visibility = plan.IsPrivate ? "private" : "public";
        jobs.Confirm($"Create {visibility} repository {plan.Destination.Remote} and write files to {plan.Checkout}?", () =>
            jobs.Run("Chat", async ct =>
            {
                await chat.ConfirmProjectAsync(scope, message.Id, ct).ConfigureAwait(true);
                session.Apply(await chat.ReadAggregateAsync(scope, ct).ConfigureAwait(true));
                workspace.Reload();
            }));
    }
}