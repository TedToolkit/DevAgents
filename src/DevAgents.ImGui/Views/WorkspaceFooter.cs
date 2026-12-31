// -----------------------------------------------------------------------
// <copyright file="WorkspaceFooter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Options;

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed partial class WorkspaceFooter(Widgets ui, UiJobs jobs, WorkspaceModel model, Navigation nav,
    WorkSummary summary, WorkspaceBrowser browser, ReviewsPage reviews, IAgentActivityService activity, ActivityTicker ticker,
    IRuntimeService runtime, IChatService conversations, ChatModel chat, ITaskService tasks, Preferences preferences,
    AgentRuntimeOptions runtimeOptions, IApplicationUpdateService? updates = null)
{
    private static readonly Vector4 _warning = Widgets.Color(0xb76308);

    private static readonly Vector4 _danger = Widgets.Color(0xd43545);

    private static readonly Vector4 _green = Widgets.Color(0x108563);

    private static readonly Vector4 _purple = Widgets.Color(0x7855ce);

    private IReadOnlyList<ActiveChatSessionSummary> _sessions = [];

    private string? _root;

    private int _revision = -1;

    private string? _request;

    private string? _popup;

    private bool _refresh;

    private bool _tickerHovered;

    private bool _scrollActivity;

    private string _query = "";

    public bool ShowChat { get; private set; }

    public bool ShowSettings { get; private set; }

    public bool IsOpen { get; private set; }

    public void Open(string name, bool refresh = true)
    {
        _refresh = refresh;
        _request = name;
    }

    public void Draw(bool chatVisible)
    {
        chat.Visible = chatVisible;
        ShowChat = false;
        ShowSettings = false;
        if (chatVisible && chat.Current?.Context is { } context)
        {
            chat.Unread.Remove(context);
        }

        if (_root != model.Root || _revision != chat.SessionRevision)
        {
            if (_root != model.Root)
            {
                chat.Unread.Clear();
                _sessions = [];
            }

            _root = model.Root;
            _revision = chat.SessionRevision;
            RefreshSessions();
        }

        var scale = ui.Scale;
        var size = Gui.GetIO().DisplaySize;
        Gui.SetCursorPosY(size.Y - (35 * scale));
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.ChildBg, Vector4.Lerp(ui.Canvas, ui.Muted, 0.06f));
        using var pad = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        using var spacing = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        using var bar = ImGuiRaii.Child("Status", new Vector2(0, 35 * scale), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!bar)
        {
            return;
        }

        var at = Gui.GetWindowPos();
        Gui.GetWindowDrawList().AddLine(at, at + new Vector2(size.X, 0), Gui.GetColorU32(ImGuiCol.Border));
        Gui.SetCursorPos(new Vector2(10, 3) * scale);
        var taskX = Gui.GetCursorPosX();
        TaskButton();
        Gui.SameLine(0, 5 * scale);
        var reviewX = Gui.GetCursorPosX();
        ReviewButton();
        Gui.SameLine(0, 6 * scale);
        var sessionsX = Gui.GetCursorPosX();
        Gui.GetWindowDrawList().AddLine(at + new Vector2(sessionsX - (3 * scale), 11 * scale),
            at + new Vector2(sessionsX - (3 * scale), 24 * scale), Gui.GetColorU32(ImGuiCol.Border));
        SessionsButton();
        var start = Gui.GetItemRectMax().X + (8 * scale);
        var end = RuntimeButtons(size.X, start);
        Gui.SetCursorPos(new Vector2(start, 3 * scale));
        ActivityButton(end - start);
        var anchor = (_request ?? _popup) switch
        {
            "Tasks" => taskX,
            "Reviews" => reviewX,
            "Sessions" => sessionsX,
            "Usage" => size.X - (12 * scale),
            _ => (start + end) / 2,
        };
        Popup(anchor, at.Y);
    }

    private void TaskButton()
    {
        var counts = summary.Tasks;
        if (!ui.SummaryButton("Tasks", Glyph.Clipboard, _green, counts.Active,
        [
            (Glyph.Attention, counts.Count(TaskDisplayStatus.NeedsInput), _warning),
            (Glyph.Decision, counts.Count(TaskDisplayStatus.NeedsConfirmation), _warning),
            (Glyph.Failure, counts.Count(TaskDisplayStatus.Failed), _danger),
            (Glyph.Send, counts.Count(TaskDisplayStatus.Delivering), _green),
            (Glyph.Activity, counts.Count(TaskDisplayStatus.Running), ui.Accent),
        ]))
        {
            return;
        }

        Open("Tasks");
    }

    private void ReviewButton()
    {
        var counts = summary.Reviews;
        if (!ui.SummaryButton("Reviews", Glyph.Review, Widgets.Color(0x137e94), counts.Active,
        [
            (Glyph.Activity, counts.Count(ReviewExecutionStatus.Running), ui.Accent),
            (Glyph.Clock, counts.Count(ReviewExecutionStatus.Queued), ui.Muted),
            (Glyph.Decision, counts.Count(ReviewExecutionStatus.ReadyForTriage), _warning),
            (Glyph.Send, counts.Count(ReviewExecutionStatus.Publishing), _green),
            (Glyph.Stop, counts.Count(ReviewExecutionStatus.Paused), ui.Muted),
            (Glyph.Failure, counts.Count(ReviewExecutionStatus.Failed), _danger),
        ]))
        {
            return;
        }

        Open("Reviews");
    }

    private int RunningCount()
    {
        return tasks.PreparationQueue.TotalCount + (chat.Busy ? 1 : 0) + (jobs.Busy("Validate") ? 1 : 0);
    }

    private void SessionsButton()
    {
        var work = RunningCount();
        var pending = Math.Max(chat.Current?.Pending.Count ?? 0, _sessions.Count(s => s.PendingDecisionCount > 0));
        if (!ui.SummaryButton("Agent sessions", Glyph.ChatInactive, _purple, _sessions.Count,
        [
            (Glyph.Activity, work, ui.Accent),
            (Glyph.Chat, chat.Unread.Count, _purple),
            (Glyph.Decision, pending, _warning),
        ], true))
        {
            return;
        }

        Open("Sessions");
    }

    private void Popup(float x, float bottom)
    {
        if (_request is not null)
        {
            _popup = _request;
            _scrollActivity = _popup == "Activity";
            _request = null;
            if (_popup == "Sessions")
            {
                RefreshSessions();
            }

            if (_refresh && _popup == "Usage")
            {
                RefreshUsage(false);
            }

            Gui.OpenPopup("##footer");
        }

        IsOpen = Gui.IsPopupOpen("##footer");
        if (!IsOpen)
        {
            return;
        }

        var scale = ui.Scale;
        var width = _popup switch
        {
            "Activity" => 550,
            "Usage" => 414,
            "Sessions" => 405,
            _ => 330,
        };
        var pivot = _popup switch
        {
            "Activity" => 0.5f,
            "Usage" => 1f,
            _ => 0f,
        };
        Gui.SetNextWindowPos(new Vector2(x, bottom - (5 * scale)), ImGuiCond.Always, new Vector2(pivot, 1));
        Gui.SetNextWindowSizeConstraints(new Vector2(width, 75) * scale,
            new Vector2(width * scale, Math.Min(bottom - (12 * scale), (_popup == "Usage" ? 640 : 510) * scale)));
        using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 13) * scale);
        using var spacing = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(7, 8) * scale);
        using var font = ImGuiRaii.Font(Gui.GetFont(), 13 * scale);
        using var popup = ImGuiRaii.Popup("##footer", ImGuiWindowFlags.AlwaysAutoResize);
        if (!popup)
        {
            return;
        }

        var min = Gui.GetWindowPos();
        Gui.GetWindowDrawList().AddRect(min, min + Gui.GetWindowSize(), Gui.GetColorU32(ImGuiCol.Border), 8 * scale);
        if (_popup == "Usage")
        {
            Usage();
            return;
        }

        ui.Heading(_popup!, 15);
        Gui.Separator();
        switch (_popup)
        {
            case "Tasks":
                Breakdown(summary.Tasks, ChatTabKind.Tasks);
                break;

            case "Reviews":
                Breakdown(summary.Reviews, ChatTabKind.Reviews);
                break;

            case "Sessions":
                Sessions();
                break;

            case "Activity":
                Activity();
                break;
        }
    }

    private void Breakdown<T>(StatusFilter<T> filter, ChatTabKind tab)
        where T : struct, Enum
    {
        Group(false, filter.Active, "All active");
        Group(true, filter.Archived, "Archived");

        void Group(bool archived, int total, string label)
        {
            using var id = ImGuiRaii.ID(label);
            var rows = filter.Order.Where(state => filter.IsArchived(state) == archived).ToArray();
            var scale = ui.Scale;
            var at = Gui.GetCursorScreenPos();
            var size = new Vector2(Gui.GetContentRegionAvail().X, (34 + (rows.Length * 26)) * scale);
            var draw = Gui.GetWindowDrawList();
            draw.AddRectFilled(at, at + size, Gui.GetColorU32(ui.Rail), 8 * scale);
            draw.AddRect(at, at + size, Gui.GetColorU32(ImGuiCol.Border), 8 * scale);
            using var spacing = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            if (ui.StatusRow(label, total, null, ui.Muted))
            {
                Select(archived, null);
            }

            foreach (var state in rows)
            {
                var name = state.ToString();
                var (icon, tint) = name switch
                {
                    "NeedsInput" => (Glyph.Attention, _warning),
                    "NeedsConfirmation" or "ReadyForTriage" => (Glyph.Decision, _warning),
                    "Failed" or "Blocked" => (Glyph.Failure, _danger),
                    "Delivering" or "Publishing" => (Glyph.Send, _green),
                    "Running" => (Glyph.Activity, ui.Accent),
                    "Queued" => (Glyph.Clock, ui.Muted),
                    "Paused" => (Glyph.Stop, ui.Muted),
                    "Done" or "Published" => (Glyph.Check, _green),
                    "Cancelled" => (Glyph.Close, ui.Muted),
                    _ => (Glyph.Clipboard, ui.Muted),
                };
                if (ui.StatusRow(Caption(name), filter.Count(state), icon, tint))
                {
                    Select(null, state);
                }
            }

            Gui.Dummy(new Vector2(0, 11 * scale));
        }

        void Select(bool? archive, T? status)
        {
            filter.Select(archive, status);
            if (tab == ChatTabKind.Reviews)
            {
                reviews.IncludeClosed();
            }

            browser.ShowList(tab);
            Gui.CloseCurrentPopup();
        }
    }

    private static string Caption(string name)
    {
        return name switch
        {
            "NeedsInput" => "Waiting for human input",
            "NeedsConfirmation" => "Needs confirmation",
            "ReadyForTriage" => "Ready for triage",
            _ => name,
        };
    }
}