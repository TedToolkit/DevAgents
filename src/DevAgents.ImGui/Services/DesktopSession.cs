// -----------------------------------------------------------------------
// <copyright file="DesktopSession.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Services;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class DesktopSession(DesktopWindow window, Widgets widgets, WorkspaceShell shell, WorkspaceModel workspace,
    UiJobs jobs, Navigation nav, IRuntimeService runtime, ChatModel chat, ChatPane pane, RenderScheduler scheduler,
    IAgentActivityService activity, IAppearanceService appearance, INotificationService notifications, WorkspaceFooter footer,
    WorkSummary summary, IApplicationUpdateService? updates = null)
{
    private int _wakeCount;

    private int _afterDigest;

    private int _waitingFrames;

    public void Run(ISingleInstanceLease? lease, string? capture)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(jobs);
        if (lease is not null)
        {
            lease.ActivationRequested += Activate;
        }

        try
        {
            if (capture is not null)
            {
                Directory.CreateDirectory(capture);
            }

            runtime.Changed += RuntimeChanged;
            activity.Changed += Invalidate;
            appearance.Changed += Invalidate;
            notifications.Changed += Invalidate;
            updates?.Changed += Invalidate;
            using var timeout = capture is null ? null : new CancellationTokenSource(TimeSpan.FromMinutes(1));
            using var wake = timeout?.Token.Register(scheduler.RequestFrame);
            window.Run(scale =>
            {
                widgets.Initialize(scale, window.Icons);
                workspace.Start(capture is null);
                if (capture is not null)
                {
                    return;
                }

                jobs.Run("Runtime monitor", runtime.MonitorAsync);
                if (updates is null)
                {
                    return;
                }

                jobs.Run("Update monitor", updates.MonitorAsync);
            }, jobs.Pump, shell.Draw, capture is null ? null : frame =>
            {
                if (timeout!.IsCancellationRequested)
                {
                    throw new TimeoutException("The desktop check did not complete within one minute.");
                }

                return Capture(capture, frame);
            });
        }
        finally
        {
            if (lease is not null)
            {
                lease.ActivationRequested -= Activate;
            }

            runtime.Changed -= RuntimeChanged;
            activity.Changed -= Invalidate;
            appearance.Changed -= Invalidate;
            notifications.Changed -= Invalidate;
            updates?.Changed -= Invalidate;
            workspace.Stop();
            jobs.Stop();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private void RuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        footer.InvalidateRuntime();
        scheduler.RequestFrame();
    }

    private void Invalidate(object? sender, EventArgs args)
    {
        scheduler.RequestFrame();
    }

    private void Activate(object? sender, EventArgs args)
    {
        window.Activate();
    }

    private string? Capture(string directory, int frame)
    {
        if (jobs.Error is { } error)
        {
            throw new InvalidOperationException(error);
        }

        if (frame == 0 && workspace.Root is null && workspace.Recent.Count == 0)
        {
            window.Close();
            return Path.Combine(directory, "Empty-workspace.png");
        }

        if (frame == 2)
        {
            // Exercise the sleeping event loop and overflow the per-frame continuation budget.
            _ = Task.Run(async () =>
            {
                await Task.Delay(300).ConfigureAwait(false);
                for (var i = 0; i < 300; i++)
                {
                    jobs.Post(_ => _wakeCount++, null);
                }
            });
        }

        if (frame >= 2 && _wakeCount < 300)
        {
            _waitingFrames++;
            return null;
        }

        frame -= _waitingFrames;
        if (frame >= 52 && frame < 76)
        {
            scheduler.RequestFrame();
            return CheckComposer(directory, frame - 52);
        }

        if (frame >= 76)
        {
            frame -= 24;
        }

        if (frame > 69 && _afterDigest == 0 && chat.Busy)
        {
            // The digest continuation will wake us. Its duration is independent of renderer speed.
            return null;
        }

        scheduler.RequestFrame();
        if (_afterDigest != 0)
        {
            var step = frame - _afterDigest;
            return step <= 11 ? CheckReader(directory, step) : CaptureTabs(directory, step - 11);
        }

        const string draft = "中文输入测试，Hello DevAgents！";
        var project = workspace.Projects[0];
        switch (frame)
        {
            case 6:
                nav.Go(new(project.Identity));
                break;

            case 10:
                nav.Go(new(project.Identity, Item: project.Project.Issues.Issues is [var issue, ..] ? issue.Issue.Id : null));
                break;

            case 14:
                nav.Go(new(project.Identity, ChatTabKind.Tasks));
                break;

            case 18:
                nav.Go(new(project.Identity, ChatTabKind.Tasks, project.Tasks?.Tasks is [var task, ..] ? task.Task.Id : null));
                break;

            case 22:
                nav.Go(new(project.Identity, ChatTabKind.Reviews));
                break;

            case 26:
                nav.Go(new(project.Identity, ChatTabKind.Settings));
                break;

            case 30:
                nav.Go(new(project.Identity, ChatTabKind.Setup));
                break;

            case 34:
                shell.Panel = "Settings";
                break;

            case 38:
                shell.Panel = null;
                break;

            case 42:
                shell.Panel = null;
                nav.Go(new(project.Identity));
                break;

            case 46:
                pane.FocusEditor();
                return null;

            case 49:
                Gui.GetIO().AddInputCharactersUTF8(draft);
                return null;

            case 52:
                if (chat.Current?.Draft != draft)
                {
                    throw new InvalidOperationException("UTF-8 composer input failed.");
                }

                nav.Go(new(project.Identity, ChatTabKind.Tasks));
                break;

            case 55:
                if (chat.Current?.Draft is not { Length: 0, })
                {
                    throw new InvalidOperationException("The task view inherited the project draft.");
                }

                nav.Back();
                return null;

            case 59:
                if (chat.Current?.Draft != draft)
                {
                    throw new InvalidOperationException("The project draft was lost.");
                }

                // Local visual fixture only. These preview frames never reach a chat provider.
                chat.Current.Sending = draft;
                chat.Current.Preview = "### 中文输入测试\n\n已经收到 **中文** 和 English。";
                return null;

            case 62:
                chat.Current!.Preview += "\n\n- 消息支持 Markdown 排版\n- 流式输出保留上下文";
                return null;

            case 65:
                break;

            case 66:
                chat.Current!.Sending = null;
                chat.Current.Preview = null;
                chat.Current.Draft = "";
                chat.Current.EditorId++;
                chat.Current.Mode = ChatModeId.RecentDigest;
                chat.Send(chat.Current);
                return null;

            case > 69 when !chat.Busy && chat.Current is { Messages.Count: > 0, }:
                _afterDigest = frame;
                break;

            case > 69:
                throw new InvalidOperationException("The sample project digest produced no messages.");

            default:
                return null;
        }

        return Path.Combine(directory, $"workspace-{frame:D2}.png");
    }

    private string? CheckComposer(string directory, int step)
    {
        var session = chat.Current ?? throw new InvalidOperationException("Expected a project conversation.");
        var io = Gui.GetIO();
        switch (step)
        {
            case 0:
                io.AddFocusEvent(true);
                io.AddMousePosEvent(1147, 786);
                break;

            case 1 or 13:
                io.AddMouseButtonEvent(0, true);
                break;

            case 2 or 14:
                io.AddMouseButtonEvent(0, false);
                break;

            case 5:
                if (!pane.Expanded)
                {
                    throw new InvalidOperationException("The expanded editor did not open.");
                }

                return Path.Combine(directory, "Chat-editor.png");

            case 6 or 18:
                io.AddKeyEvent(ImGuiKey.Escape, true);
                break;

            case 7 or 19:
                io.AddKeyEvent(ImGuiKey.Escape, false);
                break;

            case 9:
                var logo = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "logo.png"));
                session.Images.Add(new("logo.png", new("image/png", logo)));
                break;

            case 12:
                io.AddMousePosEvent(1120, 650);
                return Path.Combine(directory, "Chat-attachment.png");

            case 17:
                if (!pane.Expanded)
                {
                    throw new InvalidOperationException("The PNG preview did not open.");
                }

                return Path.Combine(directory, "Chat-image.png");

            case 21:
                session.Images.Clear();
                if (pane.Expanded)
                {
                    throw new InvalidOperationException("The image viewer did not dismiss.");
                }

                break;
        }

        return null;
    }

    private string? CheckReader(string directory, int step)
    {
        var io = Gui.GetIO();
        switch (step)
        {
            case 1:
                io.AddFocusEvent(true);
                io.AddMousePosEvent(1250, 450);
                return Path.Combine(directory, "Chat-digest.png");

            case 2:
                io.AddMouseButtonEvent(0, true);
                break;

            case 3:
                io.AddMouseButtonEvent(0, false);
                break;

            case 6:
                if (!pane.Expanded)
                {
                    throw new InvalidOperationException("The full message reader did not open.");
                }

                return Path.Combine(directory, "Chat-reader.png");

            case 7:
                io.AddKeyEvent(ImGuiKey.Escape, true);
                break;

            case 8:
                io.AddKeyEvent(ImGuiKey.Escape, false);
                break;

            case 11 when pane.Expanded:
                throw new InvalidOperationException("The reader did not return to the conversation.");
        }

        return null;
    }

    private string? CaptureTabs(string directory, int step)
    {
        if (step > 16)
        {
            var index = (step - 17) / 4;
            if (index >= 5)
            {
                return CheckSummaryFilters(directory, step - 37);
            }

            var popup = index switch
            {
                0 => "Tasks",
                1 => "Reviews",
                2 => "Sessions",
                3 => "Activity",
                _ => "Usage",
            };
            if (step % 4 == 1)
            {
                if (index == 0)
                {
                    nav.Go(new());
                }

                footer.Open(popup, refresh: false);
            }
            else if (step % 4 == 0)
            {
                if (!footer.IsOpen)
                {
                    throw new InvalidOperationException($"The {popup} popup did not open.");
                }

                return Path.Combine(directory, $"{popup}-summary.png");
            }

            return null;
        }

        var tab = ((step - 1) / 4) switch
        {
            0 => ChatTabKind.Issues,
            1 => ChatTabKind.Tasks,
            2 => ChatTabKind.Reviews,
            _ => ChatTabKind.Settings,
        };
        if (step % 4 == 1)
        {
            nav.Go(new(Tab: tab));
        }

        return step % 4 == 0 ? Path.Combine(directory, $"{tab}.png") : null;
    }

    private string? CheckSummaryFilters(string directory, int step)
    {
        var io = Gui.GetIO();

        // The hidden window uses a fixed 1460 x 880 layout. Exercise hit testing on the actual buttons and rows.
        switch (step)
        {
            case 0:
                io.AddFocusEvent(true);
                io.AddKeyEvent(ImGuiKey.Escape, true);
                break;

            case 1:
                io.AddKeyEvent(ImGuiKey.Escape, false);
                break;

            case 3:
                Move(35, 17);
                break;

            case 8:
                if (!footer.IsOpen || summary.Tasks.Count(TaskDisplayStatus.Failed) == 0)
                {
                    throw new InvalidOperationException("Expected sample failures in the task summary.");
                }

                Move(90, 326);
                break;

            case 13:
                if (nav.Current.Tab != ChatTabKind.Tasks || footer.IsOpen || summary.Tasks.Status != TaskDisplayStatus.Failed
                    || summary.Tasks.Matches(TaskDisplayStatus.Done))
                {
                    throw new InvalidOperationException("Selecting Failed did not filter the task list.");
                }

                Move(188, 17);
                return Path.Combine(directory, "Failed-tasks.png");

            case 18:
                if (!footer.IsOpen || summary.Reviews.Active == 0)
                {
                    throw new InvalidOperationException("Expected active sample reviews.");
                }

                Move(230, 354);
                break;

            case 23:
                if (nav.Current.Tab != ChatTabKind.Reviews || footer.IsOpen || summary.Reviews.Archive != false
                    || summary.Reviews.Matches(ReviewExecutionStatus.Cancelled))
                {
                    throw new InvalidOperationException("Selecting All active did not filter the review list.");
                }

                return Path.Combine(directory, "Active-reviews.png");

            case 24:
                nav.Go(new());
                break;

            case 28:
                var session = chat.Current ?? throw new InvalidOperationException("Missing aggregate chat.");
                session.Mode = ChatModeId.PlanProject;
                session.Started = true;
                break;

            case 36:
                return Path.Combine(directory, "Plan-project.png");

            case 37:
                footer.PreviewUsage();
                break;

            case 42:
                if (!footer.IsOpen)
                {
                    throw new InvalidOperationException("Usage preview did not open.");
                }

                return Path.Combine(directory, "Usage-preview.png");

            case 43:
                window.Close();
                break;

            case 4 or 9 or 14 or 19:
                io.AddMouseButtonEvent(0, true);
                break;

            case 5 or 10 or 15 or 20:
                io.AddMouseButtonEvent(0, false);
                break;
        }

        return null;

        void Move(float x, float bottom)
        {
            io.AddMousePosEvent(x * widgets.Scale, io.DisplaySize.Y - (bottom * widgets.Scale));
        }
    }
}