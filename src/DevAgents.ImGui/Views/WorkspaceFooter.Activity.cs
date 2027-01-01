// -----------------------------------------------------------------------
// <copyright file="WorkspaceFooter.Activity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed partial class WorkspaceFooter
{
    private int _sessionRequest;

    private void RefreshSessions()
    {
        var request = ++_sessionRequest;
        jobs.Run($"Sessions {request}", async ct =>
        {
            var list = await conversations.ListActiveSessionsAsync(ct).ConfigureAwait(true);
            if (request != _sessionRequest)
            {
                return;
            }

            _sessions = list;
        });
    }

    private void Sessions()
    {
        if (ui.IconButton(Glyph.Refresh, "Refresh sessions"))
        {
            RefreshSessions();
        }

        if (chat.Unread.Count > 0)
        {
            Gui.SameLine();
            if (ui.Action("Mark all chats read"))
            {
                chat.Unread.Clear();
            }
        }

        var running = RunningCount();
        if (running > 0)
        {
            ui.Heading($"Running work   {running}", 13);
        }

        if (chat.InFlight is { } sending)
        {
            if (ui.Action("Stop reply"))
            {
                chat.Stop();
            }

            Gui.SameLine();
            ui.Hint(sending.Sending);
        }

        if (jobs.Busy("Validate"))
        {
            ui.Hint("Validating task...");
        }

        foreach (var item in tasks.PreparationQueue.Items)
        {
            using var id = ImGuiRaii.ID(item.RequestId.ToString());
            if (ui.IconButton(Glyph.Stop, "Cancel preparation"))
            {
                jobs.Confirm($"Cancel preparation for {item.ProjectName}?", () => tasks.CancelQueuedPreparation(item.RequestId));
                Gui.CloseCurrentPopup();
            }

            Gui.SameLine();
            if (ui.Action($"{item.ProjectName}   {item.Stage}"))
            {
                nav.Go(new(item.Project, ChatTabKind.Tasks));
                Gui.CloseCurrentPopup();
            }
        }

        if (_sessions.Count > 0)
        {
            ui.Heading($"Active chats   {_sessions.Count}", 13);
        }
        else if (running == 0)
        {
            ui.Hint("No active chat sessions.");
        }

        foreach (var session in _sessions)
        {
            var target = session.Context;
            var project = model.Projects.FirstOrDefault(p => p.Identity == target.Project
                && p.Registration.ProjectStateId == target.WorkspaceId);
            var tab = target.Tab ?? ChatTabKind.Issues;
            long? native = target.TaskId;
            if (target.IssueId is { } issue)
            {
                native = project?.Issues.FirstOrDefault(i => i.Id == issue)?.Source.Issue.Id;
            }
            else if (target.ReviewId is { } review)
            {
                native = project?.Reviews.FirstOrDefault(i => i.Id == review)?.NativeId;
                tab = ChatTabKind.Reviews;
            }
            else if (target.TaskId is not null || target.PreparationId is not null)
            {
                tab = ChatTabKind.Tasks;
            }

            using var id = ImGuiRaii.ID(target.ToString());
            var enabled = project is not null && (native.HasValue || (target.IssueId is null && target.ReviewId is null));
            var preview = session.LastPreview?.TrimStart('#', ' ').Replace("**", "", StringComparison.Ordinal);
            using var disabled = ImGuiRaii.Disabled(!enabled);
            if (ui.ActivityRow(project?.ShortName ?? session.ProjectName, tab.ToString(), $"{session.MessageCount}", Glyph.Chat,
                session.PendingDecisionCount > 0 ? _warning : _purple, Age(session.LastMessageAt), preview ?? session.ProjectName,
                null, chat.Unread.Contains(target), enabled))
            {
                nav.Go(new(target.Project, tab, native, target.PreparationId));
                ShowChat = true;
                Gui.CloseCurrentPopup();
            }

            if (session.PendingDecisionCount > 0)
            {
                ui.Hint($"{session.PendingDecisionCount} pending");
            }
        }
    }

    private void ActivityButton(float width)
    {
        ticker.Update(activity.State, _tickerHovered || (IsOpen && _popup == "Activity"));
        var progress = model.Progress;
        if (jobs.Busy("Workspace") || chat.Busy)
        {
            progress = chat.Busy ? "Responding..." : "Opening workspace...";
        }

        var current = progress is null ? ticker.Current : null;
        var title = progress ?? current?.SubjectTitle ?? current?.Detail ?? current?.EventKind.ToString() ?? "No recent activity";

        var reference = current is null ? "" : Reference(current.Target);
        var age = current is null ? "" : Age(current.Timestamp);
        if (ui.Ticker(title, reference, age, ActivityIcon(current), ActivityColor(current), width))
        {
            Open("Activity");
        }

        _tickerHovered = Gui.IsItemHovered();
    }

    private Vector4 ActivityColor(AgentActivityMessage? current)
    {
        return current?.Attention switch
        {
            AgentActivityAttention.ActionRequired => _warning,
            AgentActivityAttention.Resolved => _green,
            _ => ui.Accent,
        };
    }

    private static Glyph ActivityIcon(AgentActivityMessage? current)
    {
        return current?.EventKind switch
        {
            AgentActivityEventKind.ChatReplyReceived => Glyph.Chat,
            AgentActivityEventKind.TaskCompleted or AgentActivityEventKind.TaskValidationPassed => Glyph.Check,
            AgentActivityEventKind.TaskFailed or AgentActivityEventKind.TaskPreparationFailed => Glyph.Failure,
            AgentActivityEventKind.TasksPrepared => Glyph.Clipboard,
            _ when current?.Attention == AgentActivityAttention.ActionRequired => Glyph.Attention,
            _ => Glyph.History,
        };
    }

    private static string ActionLabel(AgentActivityMessage message)
    {
        return message.EventKind switch
        {
            AgentActivityEventKind.TaskResumedAfterRestart or AgentActivityEventKind.TaskResumed => "Resumed",
            AgentActivityEventKind.TaskCompleted => "Completed",
            AgentActivityEventKind.TaskStarted => "Started",
            AgentActivityEventKind.TasksPrepared => $"Prepared {message.Count ?? 0}",
            AgentActivityEventKind.ChatReplyReceived => "Replied",
            AgentActivityEventKind.TaskPreparationNeedsInput or AgentActivityEventKind.IssueAnalysisNeedsInput => "Needs input",
            AgentActivityEventKind.TaskPreparationNeedsConfirmation or AgentActivityEventKind.TaskValidationNeedsConfirmation
                => "Needs confirmation",
            AgentActivityEventKind.TaskFailed or AgentActivityEventKind.TaskPreparationFailed or AgentActivityEventKind.IssueAnalysisFailed
                => "Failed",
            AgentActivityEventKind.ProposalPendingApproval => "Needs approval",
            AgentActivityEventKind.TaskRecoveryNeedsAttention => "Recovery",
            _ => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(message.EventKind.ToString()).Replace('_', ' '),
        };
    }

    private static string Reference(AgentActivityTarget target)
    {
        return target.ObjectKind is { } kind && target.ObjectId is { } number
            ? new ProjectObjectReference(kind, number).ToString() : target.ProjectName.Split('/')[^1];
    }

    private static string Age(in DateTimeOffset at)
    {
        var age = DateTimeOffset.UtcNow - at;
        return age.TotalSeconds switch
        {
            < 15 => "just now",
            < 60 => $"{(int)age.TotalSeconds}s ago",
            < 3600 => $"{(int)age.TotalMinutes}m ago",
            < 86400 => $"{(int)age.TotalHours}h ago",
            _ => at.LocalDateTime.ToString("d", System.Globalization.CultureInfo.CurrentCulture),
        };
    }

    private void Activity()
    {
        var before = _query;
        ui.Search("activity", "Search activity", ref _query, 34, true);
        Gui.SameLine();
        if (ui.IconButton(Glyph.Close, "Clear search"))
        {
            _query = "";
        }

        if (ui.Action("Mark all read"))
        {
            jobs.Run("Mark read", activity.MarkAllReadAsync);
        }

        Gui.SameLine();
        if (ui.Action("Clear completed"))
        {
            jobs.Run("Clear activity", activity.ClearCompletedAsync);
        }

        using var backdrop = ImGuiRaii.StyleColor(ImGuiCol.ChildBg, ui.Panel);
        using var panel = ImGuiRaii.Child("Activity messages", new Vector2(0, 290 * ui.Scale));
        if (!panel)
        {
            return;
        }

        var any = false;
        var follow = _scrollActivity || before != _query || (Gui.GetScrollY() >= Gui.GetScrollMaxY() - 3
            && Gui.GetIO().MouseWheel >= 0);
        _scrollActivity = false;
        var messages = activity.State.Messages;
        for (var index = messages.Count - 1; index >= 0; index--)
        {
            var message = messages[index];
            var target = message.Target;
            var action = ActionLabel(message);
            var header = $"{target.ProjectName}   {Reference(target)}    {message.AgentRole}   ·   {action}";
            if (_query.Length > 0
                && !$"{header} {message.SubjectTitle} {message.Detail}".Contains(_query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            any = true;
            using var id = ImGuiRaii.ID(message.Id.ToString());
            using var disabled = ImGuiRaii.Disabled(message.Attention == AgentActivityAttention.Superseded);
            var project = model.Projects.FirstOrDefault(p => p.Identity == target.Project
                && (target.ProjectStateId == Guid.Empty || p.Registration.ProjectStateId == target.ProjectStateId));
            var reference = target.ObjectId.HasValue ? "  " + Reference(target) : "";
            var title = message.SubjectTitle ?? (message.EventKind == AgentActivityEventKind.ChatReplyReceived ? "Chat" : action);
            if (ui.ActivityRow((project?.ShortName ?? target.ProjectName) + reference, message.AgentRole.ToString(), action,
                ActivityIcon(message), ActivityColor(message), Age(message.Timestamp), title, message.Detail,
                !message.IsRead, project is not null))
            {
                jobs.Run($"Read {message.Id}", ct => activity.MarkReadAsync(message.Id, ct));
                if (project is not null)
                {
                    nav.Go(target.ObjectKind switch
                    {
                        ProjectObjectKind.Task => new(project.Identity, ChatTabKind.Tasks, target.PreviewTaskId ?? target.ObjectId),
                        ProjectObjectKind.Issue => new(project.Identity, ChatTabKind.Issues,
                            project.Issues.FirstOrDefault(i => i.Id == target.ObjectId)?.Source.Issue.Id),
                        ProjectObjectKind.Review => new(project.Identity, ChatTabKind.Reviews,
                            project.Reviews.FirstOrDefault(r => r.Id == target.ObjectId)?.NativeId),
                        _ when target.PreparationId.HasValue => new(project.Identity, ChatTabKind.Tasks, Preparation: target.PreparationId),
                        _ => new(project.Identity),
                    });
                    ShowChat = target.OpenChat;
                    Gui.CloseCurrentPopup();
                }
            }
        }

        if (!any)
        {
            ui.Hint("No matching activity.");
            return;
        }

        if (!follow)
        {
            return;
        }

        Gui.SetScrollHereY(1);
    }
}