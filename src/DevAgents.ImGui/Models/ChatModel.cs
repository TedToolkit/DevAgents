// -----------------------------------------------------------------------
// <copyright file="ChatModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class ChatModel(WorkspaceModel workspace, Navigation nav, IChatService chat, IChatModeRegistry registry,
    UiJobs jobs, IWorkspaceService projects, IChatDictationService? dictation = null)
{
    private readonly Dictionary<(ChatContext?, AggregateChatScope?), Conversation> _sessions = [];

    private CancellationTokenSource? _turn;

    private TaskCompletionSource? _recording;

    private int _generation;

    public Conversation? InFlight { get; private set; }

    public bool Visible { get; set; }

    public int SessionRevision { get; private set; }

    public HashSet<ChatContext> Unread { get; } = [];

    public Conversation? Current { get; private set; }

    public bool Dictating
    {
        get
        {
            return _recording is not null;
        }
    }

    public bool HasDictation
    {
        get
        {
            return dictation is not null;
        }
    }

    public bool Busy
    {
        get
        {
            return jobs.Busy("Chat");
        }
    }

    public int SessionId { get; private set; }

    public void Select()
    {
        var route = nav.Current;
        var project = workspace.Selected;
        ChatContext? context = null;
        AggregateChatScope? scope = null;
        if (project is null)
        {
            scope = route.Group ?? new(route.Home ? null : workspace.Root);
            scope = scope with { Tab = route.Tab == ChatTabKind.Issues ? null : route.Tab, };
        }
        else
        {
            context = new(project.Registration.ProjectStateId, project.Identity);
            context = route.Tab switch
            {
                ChatTabKind.Issues when route.Detail => project.Issue(route.Item) is { } issue
                    ? context with { IssueId = issue.Id, } : null,
                ChatTabKind.Reviews when route.Detail => project.Review(route.Item) is { } review
                    ? context with { ReviewId = review.Id, } : null,
                ChatTabKind.Tasks when route.Detail => context with { TaskId = (int?)route.Item, PreparationId = route.Preparation, },
                ChatTabKind.Issues => context,
                _ => context with { Tab = route.Tab, },
            };
        }

        if (context is null && scope is null)
        {
            Current = null;
            return;
        }

        if (Current is not null && Current.Context == context && Current.Scope == scope)
        {
            return;
        }

        if (!_sessions.TryGetValue((context, scope), out var session))
        {
            session = new(context, scope, registry);
            _sessions.Add((context, scope), session);
        }

        SessionId++;
        Current = session;
        Refresh(session);
    }

    public void Refresh(Conversation session)
    {
        if (session.Sending is not null || session.Reading)
        {
            return;
        }

        session.Reading = true;
        jobs.Run($"Conversation {++_generation}", async ct =>
        {
            try
            {
                if (session.Context is { } context)
                {
                    session.Apply(await chat.ReadAsync(context, ct).ConfigureAwait(true));
                }
                else
                {
                    session.Apply(await chat.ReadAggregateAsync(session.Scope!, ct).ConfigureAwait(true));
                }
            }
            finally
            {
                session.Reading = false;
            }
        });
    }

    public bool PrioritizeBlockers()
    {
        return Current?.Context?.TaskId is { } taskId && workspace.Selected?.Tasks?.Tasks.FirstOrDefault(t => t.Task.Id == taskId)?.Status
            is PreparedTaskStatus.Blocked or PreparedTaskStatus.Paused or PreparedTaskStatus.NeedsConfirmation;
    }

    public void LoadBranches(Conversation session)
    {
        if (session.Branches is not null || session.Context is not { } context)
        {
            return;
        }

        var fallback = workspace.Selected?.Registration.LastKnownDefaultBranch;
        var previous = session.Messages.LastOrDefault(m => m.AuditPlan is not null)?.AuditPlan?.Branch;
        if (session.Branch.Length == 0)
        {
            session.Branch = previous ?? fallback ?? "";
        }

        session.Branches = Array.Empty<string>();
        jobs.Run($"Chat branches {++_generation}", async ct =>
        {
            var branches = await projects.ListBranchesAsync(context.Project, ct).ConfigureAwait(true);
            session.Branches = branches.Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.Ordinal).ToArray();
            if (session.Branch.Length != 0 || session.Branches.Length == 0)
            {
                return;
            }

            session.Branch = session.Branches[0];
        });
    }

    public void Stop()
    {
        _turn?.Cancel();
    }

    public void Send(Conversation session)
    {
        if (Busy || session.Reading || session != Current || Dictating)
        {
            return;
        }

        var text = session.Draft;
        var mode = session.Mode;
        var revision = session.Revision;
        var images = session.Images.Count == 0 ? null : session.Images.Select(i => i.Image).ToArray();
        var branch = session.NeedsBranch && !string.IsNullOrWhiteSpace(session.Branch) ? session.Branch : null;
        session.Started = true;
        session.Stopped = false;
        session.Follow = true;
        session.Sending = string.IsNullOrWhiteSpace(text) ? mode.ToString() : text;
        jobs.Run("Chat", async ct =>
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _turn = request;
            InFlight = session;
            var progress = new Progress<string>(value =>
            {
                if (_turn != request || request.IsCancellationRequested)
                {
                    return;
                }

                session.Preview = value;
            });
            try
            {
                if (session.Context is { } context)
                {
                    session.Apply(await chat.StreamAsync(context, mode, text, revision?.Id, revision?.Revision,
                        progress, request.Token, branch, images).ConfigureAwait(true));
                }
                else if (mode == ChatModeId.PlanProject && session.Destination is { } destination)
                {
                    session.Apply(await chat.PlanProjectAsync(session.Scope!, destination, text, request.Token).ConfigureAwait(true));
                }
                else
                {
                    session.Apply(await chat.StreamAggregateAsync(session.Scope!, mode, text, progress, request.Token, images)
                        .ConfigureAwait(true));
                }

                if (session.Context is { } completed && (!Visible || session != Current))
                {
                    Unread.Add(completed);
                }

                session.Draft = "";
                session.EditorId++;
                session.Revision = null;
                session.Images.Clear();
                session.Answers = null;
                workspace.Reload();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                session.Stopped = true;
                throw;
            }
            finally
            {
                _turn = null;
                InFlight = null;
                SessionRevision++;
                session.Preview = null;
                session.Sending = null;
                if (request.IsCancellationRequested || session.Draft.Length > 0)
                {
                    Refresh(session);
                }
            }
        });
    }

    public void Decide(Conversation session, ChatDecision decision, bool accept)
    {
        var verb = decision.CanRetry() ? "Retry" : "Approve";
        if (!accept)
        {
            verb = "Reject";
        }

        jobs.Confirm($"{verb} {decision.Title} (revision {decision.Revision})?\n{decision.Destination}", () =>
            jobs.Run("Chat", async ct =>
            {
                if (accept && decision.CanRetry())
                {
                    await chat.RetryAsync(decision.Context, decision.Id, decision.Revision, ct).ConfigureAwait(true);
                }
                else
                {
                    await chat.DecideAsync(decision.Context, decision.Id, decision.Revision, accept, ct).ConfigureAwait(true);
                }

                SessionRevision++;
                session.Revision = null;
                Refresh(session);
                workspace.Reload();
            }));
    }

    public void Clear(Conversation session)
    {
        if (session.Messages.Count == 0 && session.Draft.Length == 0 && session.Images.Count == 0)
        {
            session.Reset();
            return;
        }

        jobs.Confirm("Finish this chat? Its session will be archived and the draft discarded.", () => jobs.Run("Chat", async ct =>
        {
            if (session.Context is { } context)
            {
                session.Apply(await chat.ClearAsync(context, ct).ConfigureAwait(true));
            }
            else
            {
                session.Apply(await chat.ClearAggregateAsync(session.Scope!, ct).ConfigureAwait(true));
            }

            SessionRevision++;
            session.Reset();
        }));
    }

    public void Dictate(Conversation session)
    {
        if (_recording is not null)
        {
            _recording.TrySetResult();
            return;
        }

        jobs.Run("Dictation", async ct =>
        {
            _recording = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                session.Draft += await dictation!.DictateAsync(_recording.Task, new Progress<int>(), ct).ConfigureAwait(true);
                session.EditorId++;
            }
            finally
            {
                _recording = null;
            }
        });
    }
}