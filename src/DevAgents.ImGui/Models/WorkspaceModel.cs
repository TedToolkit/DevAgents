// -----------------------------------------------------------------------
// <copyright file="WorkspaceModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.ImGui.Services;

namespace DevAgents.ImGui.Models;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class WorkspaceModel(IWorkspaceService workspace, IManagedIssueService issues, ITaskService tasks,
    Navigation navigation, UiJobs jobs, RenderScheduler scheduler, IReviewWorkflowService reviews)
{
    private WorkspaceState? _previous;

    private long _revision;

    private int _invalidated;

    private volatile string? _progress;

    public string? Progress
    {
        get
        {
            return _progress;
        }
    }

    public long DataVersion { get; private set; }

    public IReadOnlyList<ProjectData> Projects { get; private set; } = [];

    public IReadOnlyList<RecentWorkspace> Recent { get; private set; } = [];

    public string? Root
    {
        get
        {
            return workspace.State.Root;
        }
    }

    public string Title
    {
        get
        {
            return Root is { } path ? Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) : "DevAgents";
        }
    }

    public ProjectData? Selected
    {
        get
        {
            return Projects.FirstOrDefault(p => p.Identity == navigation.Current.Project);
        }
    }

    public long? Account(ProjectData project)
    {
        return project.Registration.ConnectionAccountId
            ?? workspace.State.Connections.FirstOrDefault(c => c.Connection.Id == project.Registration.ConnectionId)?.Connection.AccountId;
    }

    public IReadOnlyList<ProjectData> VisibleProjects()
    {
        if (Selected is { } project)
        {
            return [project,];
        }

        if (navigation.Current.Group is not { } group)
        {
            return Projects;
        }

        return Projects.Where(item => GroupFor(item) == group).ToArray();
    }

    public AggregateChatScope GroupFor(ProjectData project)
    {
        var identity = project.Identity;
        var owner = project.Name.LastIndexOf('/', StringComparison.Ordinal);
        return new(Root, identity.Provider, RepositoryIdentity.ServerLabel(identity.Provider, identity.ApiBaseUri),
            owner < 0 ? null : project.Name[..owner]);
    }

    public void Start(bool monitor)
    {
        ReadRecent();
        Update();
        workspace.StateChanged += OnWorkspaceChanged;
        reviews.WorkflowChanged += ReviewChanged;
        tasks.WorkflowChanged += Invalidate;
        tasks.PreparationQueueChanged += Invalidate;
        if (!monitor)
        {
            return;
        }

        jobs.Run("Workspace monitor", workspace.MonitorAsync);
        jobs.Run("Connections", workspace.LoadConnectionsAsync);
    }

    public void Stop()
    {
        workspace.StateChanged -= OnWorkspaceChanged;
        reviews.WorkflowChanged -= ReviewChanged;
        tasks.WorkflowChanged -= Invalidate;
        tasks.PreparationQueueChanged -= Invalidate;
    }

    public void ReadRecent()
    {
        jobs.Run("Recent workspaces", async ct =>
            Recent = await workspace.ReadRecentWorkspacesAsync(ct).ConfigureAwait(true));
    }

    public void Open(string? path)
    {
        jobs.Run("Workspace", async ct =>
        {
            if (path is null)
            {
                await workspace.CloseAsync(ct).ConfigureAwait(true);
            }
            else
            {
                await workspace.OpenAsync(path, ct).ConfigureAwait(true);
            }

            navigation.Reset();
            Reload();
            ReadRecent();
        });
    }

    public void Reload()
    {
        Interlocked.Exchange(ref _invalidated, 1);
        scheduler.RequestFrame();
    }

    public void Update()
    {
        var state = workspace.State;
        var reload = Interlocked.Exchange(ref _invalidated, 0) != 0;
        if (!reload && ReferenceEquals(state, _previous))
        {
            return;
        }

        if (_previous?.Root != state.Root)
        {
            Projects = [];
            navigation.Reset();
        }

        _previous = state;
        DataVersion++;
        var data = Projects.ToDictionary(p => p.Identity);
        Projects = state.Projects.Select(project =>
        {
            if (!reload && data.TryGetValue(project.Registration.Identity, out var cached)
                && ReferenceEquals(cached.Project, project))
            {
                return cached;
            }

            var entry = new ProjectData(project);
            var id = ++_revision;
            jobs.Run($"Issues {id}", async ct => entry.Issues = await issues.ReadAsync(entry.Identity, ct).ConfigureAwait(true));
            jobs.Run($"Reviews {id}", async ct => entry.Reviews = await issues.ReadReviewsAsync(entry.Identity, ct).ConfigureAwait(true));
            if (project.Reviews?.Reviews.Count > 0)
            {
                jobs.Run($"Review summaries {id}", async ct =>
                {
                    var summaries = await reviews.LoadProjectSummariesAsync(entry.Identity, ct).ConfigureAwait(true);
                    foreach (var summary in summaries.Where(s => s.ProjectStateId == entry.Registration.ProjectStateId))
                    {
                        entry.ReviewStatuses.TryAdd(summary.PullRequestNumber, summary.Status);
                    }

                    DataVersion++;
                });
            }

            jobs.Run($"Tasks {id}", async ct =>
            {
                entry.Tasks = await tasks.ReadLocalInWorkspaceAsync(state.Root!, entry.Registration.ProjectStateId,
                    entry.Identity, ct).ConfigureAwait(true);
                DataVersion++;
            });
            return entry;
        }).ToArray();
    }

    private void ReviewChanged(object? sender, ReviewWorkflowChangedEventArgs args)
    {
        jobs.Post(_ =>
        {
            var entry = Projects.FirstOrDefault(p => p.Registration.ProjectStateId == args.ProjectStateId);
            if (entry is null)
            {
                return;
            }

            entry.ReviewStatuses[args.PullRequestNumber] = args.Status;
            DataVersion++;
        }, null);
    }

    private void OnWorkspaceChanged(object? sender, EventArgs args)
    {
        scheduler.RequestFrame();
    }

    private void Invalidate(object? sender, EventArgs args)
    {
        if (args is TaskWorkflowChangedEventArgs { Kind: TaskWorkflowChangeKind.LiveProgress, } update)
        {
            _progress = $"{update.ActiveStageTitle}   {update.ProgressMessage}";
            scheduler.RequestFrame();
            return;
        }

        _progress = null;
        Reload();
    }
}