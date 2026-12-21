using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Desktop;

internal sealed partial class WorkspaceBrowserViewModel(IWorkspaceService workspace) : ObservableObject
{
    private bool _applying;

    private bool _running;

    private bool _switching;

    private long _workspaceGeneration;

    private Task _settingsSave = Task.CompletedTask;

    public event EventHandler? ContextChanging;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveDirectory))]
    public partial string? RootDirectory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentWorkspaces))]
    public partial IReadOnlyList<RecentWorkspace> RecentWorkspaces { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatchingRecentWorkspaces))]
    public partial IReadOnlyList<RecentWorkspace> VisibleRecentWorkspaces { get; set; } = [];

    public bool HasRecentWorkspaces
    {
        get
        {
            return RecentWorkspaces.Count > 0;
        }
    }

    public bool HasMatchingRecentWorkspaces
    {
        get
        {
            return VisibleRecentWorkspaces.Count > 0;
        }
    }

    [ObservableProperty]
    public partial string RecentSearch { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowConnectionSettings { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "Workspace";

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial RepositoryPlatform RemoteProvider { get; set; } = RepositoryPlatform.GitHub;

    public IReadOnlyList<RepositoryPlatform> RemoteProviders { get; } = Enum.GetValues<RepositoryPlatform>();

    [ObservableProperty]
    public partial string RemoteAddress { get; set; } = "";

    [ObservableProperty]
    public partial string Token { get; set; } = "";

    [ObservableProperty]
    public partial bool AllowSessionOnly { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteChoice))]
    [NotifyPropertyChangedFor(nameof(HasGitHubRemote))]
    [NotifyPropertyChangedFor(nameof(HasUnmanagedRemote))]
    public partial IReadOnlyList<GitRemote> Remotes { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    [NotifyPropertyChangedFor(nameof(ResourceOwnerHint))]
    public partial GitRemote? SelectedRemote { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteChoice))]
    [NotifyPropertyChangedFor(nameof(HasConnections))]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    public partial IReadOnlyList<ConnectionObservation> Connections { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsGitHubCredentials))]
    public partial bool EnterNewToken { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsGitHubCredentials))]
    public partial ConnectionObservation? SelectedConnection { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProjects))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    public partial IReadOnlyList<WorkspaceProjectGroup> Groups { get; set; } = [];

    public bool HasProjects
    {
        get
        {
            return Groups.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(HasUnlinkedProject))]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteSetup))]
    [NotifyPropertyChangedFor(nameof(HasGitHubRemote))]
    [NotifyPropertyChangedFor(nameof(HasUnmanagedRemote))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(ActiveDirectory))]
    [NotifyPropertyChangedFor(nameof(UnmanagedRemoteMessage))]
    public partial WorkspaceProjectEntry? SelectedEntry { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject))]
    [NotifyPropertyChangedFor(nameof(HasUnlinkedProject))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(NeedsReconnect))]
    public partial ProjectObservation? SelectedProject { get; set; }

    public bool HasProject
    {
        get
        {
            return SelectedProject is not null;
        }
    }

    public bool HasSelection
    {
        get
        {
            return SelectedEntry is not null;
        }
    }

    public bool HasUnlinkedProject
    {
        get
        {
            return HasSelection && !HasProject;
        }
    }

    public bool NeedsRemoteSetup
    {
        get
        {
            return SelectedEntry?.Checkout is { HasConfiguredRemotes: false, };
        }
    }

    public bool HasGitHubRemote
    {
        get
        {
            return Remotes.Count > 0;
        }
    }

    public string ResourceOwnerHint
    {
        get
        {
            return SelectedRemote is { } remote ? $"Resource owner: {remote.FullName.Split('/')[0]}" : "Select a repository remote.";
        }
    }

    public bool HasUnmanagedRemote
    {
        get
        {
            return HasUnlinkedProject && !NeedsRemoteSetup && !HasGitHubRemote;
        }
    }

    public string UnmanagedRemoteMessage
    {
        get
        {
            return SelectedEntry?.Checkout is { Remotes.Count: 0, HasOtherRemotes: true, }
                ? "An existing Git remote could not be recognized. Check its Git configuration, then refresh."
                : "A remote is configured. GitLab and self-managed project integration is pending.";
        }
    }

    public bool HasConnections
    {
        get
        {
            return Connections.Count > 0;
        }
    }

    public bool NeedsGitHubCredentials
    {
        get
        {
            return EnterNewToken || SelectedConnection?.Connected != true;
        }
    }

    public bool CanUseActiveContext
    {
        get
        {
            return HasProject || (!HasSelection && Groups.SelectMany(group => group.Projects).Any(entry => entry.Project is not null));
        }
    }

    public bool CanRelink
    {
        get
        {
            return SelectedRemote is { } remote && Connections.Any(item => item.Connected)
                && Groups.SelectMany(group => group.Projects).Any(entry => entry.Project?.Registration.LastKnownFullName == remote.FullName
                    && entry.RelativePath != SelectedEntry?.RelativePath);
        }
    }

    public bool NeedsRemoteChoice
    {
        get
        {
            return Remotes.Count > 1;
        }
    }

    public bool NeedsReconnect
    {
        get
        {
            return SelectedProject?.Issues.State == IssueSyncState.Disconnected;
        }
    }

    public string? ActiveDirectory
    {
        get
        {
            return RootDirectory is { } root && SelectedEntry is { } entry
                ? Path.GetFullPath(entry.RelativePath, root)
                : RootDirectory;
        }
    }

    [ObservableProperty]
    public partial bool ShowManagement { get; set; } = true;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial bool CandidatesOnly { get; set; } = true;

    public IReadOnlyList<string> IssueStateFilters { get; } = ["All states", "open", "closed",];

    [ObservableProperty]
    public partial string IssueStateFilter { get; set; } = "All states";

    [ObservableProperty]
    public partial bool NewestFirst { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<ObservedIssue> VisibleIssues { get; set; } = [];

    [ObservableProperty]
    public partial ObservedIssue? SelectedIssue { get; set; }

    [ObservableProperty]
    public partial string IssueStatus { get; set; } = "No project selected.";

    [ObservableProperty]
    public partial string GuidanceStatus { get; set; } = "Needs verification";

    [ObservableProperty]
    public partial string TargetBranch { get; set; } = "";

    [ObservableProperty]
    public partial string Interval { get; set; } = "60";

    [ObservableProperty]
    public partial ConnectionObservation? ProjectConnection { get; set; }

    public IReadOnlyList<AssigneeMode> AssigneeModes { get; } = Enum.GetValues<AssigneeMode>();

    [ObservableProperty]
    public partial AssigneeMode AssigneeMode { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceChoice> Assignees { get; set; } = [];

    [ObservableProperty]
    public partial WorkspaceChoice? SelectedAssignee { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceLabelOption> Labels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceChoice> Milestones { get; set; } = [];

    [ObservableProperty]
    public partial WorkspaceChoice? SelectedMilestone { get; set; }

    public string ResolveActiveDirectory()
    {
        if (_switching)
        {
            throw new InvalidOperationException("Wait for the workspace to open.");
        }

        return workspace.ResolveExecutionDirectory(SelectedEntry?.RelativePath);
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _running = true;
        workspace.StateChanged += OnWorkspaceChanged;
        try
        {
            ApplyState();
            await ReadRecentsAsync(cancellationToken).ConfigureAwait(true);
            await workspace.MonitorAsync(cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            workspace.StateChanged -= OnWorkspaceChanged;
            _running = false;
            await _settingsSave.ConfigureAwait(true);
            await workspace.CloseAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    public async Task OpenFolderAsync(string path)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        ContextChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            await _settingsSave.ConfigureAwait(true);
            _workspaceGeneration++;
            SelectedEntry = null;
            ShowManagement = true;
            ShowConnectionSettings = false;
            await RunAsync(() => workspace.OpenAsync(path, CancellationToken.None)).ConfigureAwait(true);
            await ReadRecentsAsync(CancellationToken.None).ConfigureAwait(true);
            var entries = Groups.SelectMany(group => group.Projects).ToArray();
            if (entries.Length == 1)
            {
                SelectEntry(entries[0]);
            }
        }
        finally
        {
            _switching = false;
        }
    }

    [RelayCommand]
    private async Task CloseWorkspaceAsync(CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        ContextChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            await _settingsSave.ConfigureAwait(true);
            _workspaceGeneration++;
            await RunAsync(() => workspace.CloseAsync(cancellationToken)).ConfigureAwait(true);
            SelectedEntry = null;
            ShowManagement = true;
            ShowConnectionSettings = false;
        }
        finally
        {
            _switching = false;
        }
    }

    [RelayCommand]
    private async Task ForgetRecentAsync(RecentWorkspace recent, CancellationToken cancellationToken)
    {
        await RunAsync(() => workspace.ForgetRecentWorkspaceAsync(recent.Path, cancellationToken)).ConfigureAwait(true);
        await ReadRecentsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        await RunAsync(() => workspace.DiscoverAsync(cancellationToken)).ConfigureAwait(true);
    }

    [RelayCommand]
    private void ManageWorkspace()
    {
        SelectedEntry = null;
        ShowManagement = true;
        ShowConnectionSettings = false;
    }

    [RelayCommand]
    private void ManageConnections()
    {
        SelectedConnection = ProjectConnection ?? SelectedConnection;
        ShowConnectionSettings = true;
    }

    [RelayCommand]
    private void CloseConnections()
    {
        ShowConnectionSettings = false;
    }

    partial void OnRecentSearchChanged(string value)
    {
        FilterRecents();
    }

    private async Task ReadRecentsAsync(CancellationToken cancellationToken)
    {
        try
        {
            RecentWorkspaces = await workspace.ReadRecentWorkspacesAsync(cancellationToken).ConfigureAwait(true);
            FilterRecents();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or ArgumentException)
        {
            Status = "Recent workspaces could not be loaded.";
        }
    }

    private void FilterRecents()
    {
        VisibleRecentWorkspaces = RecentWorkspaces.Where(item => item.Name.Contains(RecentSearch, StringComparison.OrdinalIgnoreCase)
            || item.Path.Contains(RecentSearch, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    [RelayCommand]
    private async Task ConfigureRemoteAsync(CancellationToken cancellationToken)
    {
        if (_switching || RootDirectory is not { } root || SelectedEntry is not { } entry)
        {
            return;
        }

        await RunAsync(() => workspace.ConfigureRemoteAsync(root, entry.RelativePath, RemoteProvider, RemoteAddress, cancellationToken))
            .ConfigureAwait(true);
        if (!string.IsNullOrEmpty(Status))
        {
            return;
        }

        RemoteAddress = "";
    }

    [RelayCommand]
    private void UseAnotherToken()
    {
        EnterNewToken = true;
        SelectedConnection = null;
        Token = "";
    }

    [RelayCommand]
    private async Task LinkGitHubAsync(CancellationToken cancellationToken)
    {
        if (_switching || RootDirectory is not { } root || SelectedEntry is not { } entry || SelectedRemote is not { } remote)
        {
            return;
        }

        if (!EnterNewToken && SelectedConnection is { Connected: true, })
        {
            await RegisterCoreAsync(false, cancellationToken).ConfigureAwait(true);
            return;
        }

        var reconnect = EnterNewToken ? null : SelectedConnection?.Connection.Id;
        await ConnectCoreAsync(reconnect, new(root, entry.RelativePath, remote.Name, remote.FullName), cancellationToken)
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        await ConnectCoreAsync(null, null, cancellationToken).ConfigureAwait(true);
    }

    private async Task ConnectCoreAsync(Guid? reconnect, WorkspaceRemoteSelection? selection, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        var token = Token;
        Token = "";
        var previousConnections = Connections.Select(item => item.Connection.Id).ToHashSet();
        var progress = selection is null ? "Verifying GitHub account…" : $"Verifying access to {selection.FullName}…";
        await RunAsync(() => workspace.ConnectAsync(token, AllowSessionOnly, reconnect, cancellationToken, selection), progress)
            .ConfigureAwait(true);
        if (Connections.FirstOrDefault(item => !previousConnections.Contains(item.Connection.Id)) is { } added)
        {
            EnterNewToken = false;
            SelectedConnection = added;
        }

        if (!string.IsNullOrEmpty(Status))
        {
            return;
        }

        ShowConnectionSettings = false;
    }

    [RelayCommand]
    private async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        if (SelectedConnection is not { } connection)
        {
            return;
        }

        await ConnectCoreAsync(connection.Connection.Id, null, cancellationToken).ConfigureAwait(true);
    }

#pragma warning disable RCS1231 // AsyncRelayCommand requires CancellationToken by value.
    [RelayCommand]
    private Task RelinkAsync(CancellationToken cancellationToken)
    {
        return RegisterCoreAsync(true, cancellationToken);
    }

#pragma warning restore RCS1231
    [RelayCommand]
    private Task RemoveAsync(CancellationToken cancellationToken)
    {
        return SelectedProject is { } project
            ? RunAsync(() => workspace.RemoveAsync(project.Registration.Identity, cancellationToken))
            : Task.CompletedTask;
    }

    [RelayCommand]
    private Task RefreshAsync(CancellationToken cancellationToken)
    {
        return SelectedProject is { } project
            ? RunAsync(() => workspace.RefreshAsync(project.Registration.Identity, cancellationToken))
            : Task.CompletedTask;
    }

    [RelayCommand]
    private void SelectProject(ProjectObservation project)
    {
        SelectedEntry = Groups.SelectMany(group => group.Projects).FirstOrDefault(item => item.Project?.Registration.Identity
            == project.Registration.Identity) ?? CreateEntry(null, project);
        ShowManagement = false;
    }

    [RelayCommand]
    private void SelectEntry(WorkspaceProjectEntry entry)
    {
        SelectedEntry = entry;
        RemoteAddress = "";
        RemoteProvider = RepositoryPlatform.GitHub;
        ShowManagement = false;
        ShowConnectionSettings = false;
    }

    partial void OnSelectedConnectionChanged(ConnectionObservation? value)
    {
        if (_applying || value is null)
        {
            return;
        }

        EnterNewToken = false;
    }

    partial void OnSelectedEntryChanged(WorkspaceProjectEntry? value)
    {
        var previousRemote = _applying ? SelectedRemote : null;
        SelectedProject = value?.Project;
        Remotes = value?.Checkout?.Remotes.Where(item => item.Platform == RepositoryPlatform.GitHub).ToArray() ?? Array.Empty<GitRemote>();
        SelectedRemote = Remotes.FirstOrDefault(item => item == previousRemote)
            ?? Remotes.FirstOrDefault(item => item.Name == "origin") ?? (Remotes.Count == 1 ? Remotes[0] : null);
        if (SelectedProject is null)
        {
            IssueStatus = value?.Checkout?.Diagnostic
                ?? (Remotes.Count == 0 ? "" : "Connect GitHub to synchronize Issues.");
        }
    }

    partial void OnSelectedProjectChanged(ProjectObservation? value)
    {
        if (!_applying)
        {
            ApplySettings(value);
        }

        FilterIssues();
    }

    partial void OnIssueStateFilterChanged(string value)
    {
        FilterIssues();
    }

    partial void OnSearchChanged(string value)
    {
        FilterIssues();
    }

#pragma warning disable RCS1231 // Source-generated MVVM callback signatures require value parameters.
    partial void OnCandidatesOnlyChanged(bool value)
    {
        FilterIssues(value, NewestFirst);
    }

    partial void OnNewestFirstChanged(bool value)
    {
        FilterIssues(CandidatesOnly, value);
    }

#pragma warning restore RCS1231
    partial void OnTargetBranchChanged(string value)
    {
        SaveSettings();
    }

    partial void OnIntervalChanged(string value)
    {
        SaveSettings();
    }

    partial void OnProjectConnectionChanged(ConnectionObservation? value)
    {
        SaveSettings();
    }

    partial void OnAssigneeModeChanged(AssigneeMode value)
    {
        SaveSettings();
    }

    partial void OnSelectedAssigneeChanged(WorkspaceChoice? value)
    {
        SaveSettings();
    }

    partial void OnSelectedMilestoneChanged(WorkspaceChoice? value)
    {
        SaveSettings();
    }

    private Task RegisterCoreAsync(bool relink, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return Task.CompletedTask;
        }

        var generation = _workspaceGeneration;
        return RunAsync(async () =>
        {
            var remote = SelectedRemote ?? throw new InvalidOperationException("Inspect the checkout and select a remote.");
            var connection = SelectedConnection ?? throw new InvalidOperationException("Select a connection.");
            var root = RootDirectory ?? throw new InvalidOperationException("Open a workspace first.");
            var entry = SelectedEntry ?? throw new InvalidOperationException("Select a checkout.");
            var selection = new WorkspaceRemoteSelection(root, entry.RelativePath, remote.Name, remote.FullName);
            var identity = await workspace.RegisterAsync(Path.GetFullPath(entry.RelativePath, root), remote.Name,
                    connection.Connection.Id, relink, cancellationToken, selection)
                .ConfigureAwait(true);
            if (generation != _workspaceGeneration)
            {
                return;
            }

            ApplyState();
            var selected = Groups.SelectMany(group => group.Projects)
                .FirstOrDefault(item => item.Project?.Registration.Identity == identity);
            if (selected is null)
            {
                return;
            }

            SelectEntry(selected);
        }, "Verifying GitHub repository access…");
    }

    private async Task RunAsync(Func<Task> action, string progress = "")
    {
        IsBusy = true;
        Status = progress;
        try
        {
            await action().ConfigureAwait(true);
            Status = "";
            ApplyState();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
        {
            Status = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnWorkspaceChanged(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_running)
            {
                return;
            }

            ApplyState();
        });
    }

    private void ApplyState()
    {
        var state = workspace.State;
        var connectionId = SelectedConnection?.Connection.Id;
        var selectedPath = SelectedEntry?.RelativePath;
        _applying = true;
        try
        {
            RootDirectory = state.Root;
            IsOpen = state.Root is not null;
            Title = state.Root is { } root ? Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) : "Workspace";
            Connections = state.Connections;
            SelectedConnection = EnterNewToken ? null : Connections.FirstOrDefault(item => item.Connection.Id == connectionId)
                ?? (Connections.Count > 0 ? Connections[0] : null);
            var entries = state.DiscoveredCheckouts.Select(checkout =>
            {
                var project = state.Projects.FirstOrDefault(item => item.Registration.CheckoutPath == checkout.RelativePath);
                return CreateEntry(checkout, project);
            }).ToList();
            entries.AddRange(state.Projects.Where(project => entries.All(entry
                => entry.Project?.Registration.Identity != project.Registration.Identity))
                .Select(project => CreateEntry(null, project)));
            Groups = entries.GroupBy(entry => entry.Group, StringComparer.OrdinalIgnoreCase)
                .Select(group => new WorkspaceProjectGroup(group.Key,
                    group.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray()))
                .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            SelectedEntry = entries.FirstOrDefault(item => item.RelativePath == selectedPath);
            if (SelectedEntry is null)
            {
                ShowManagement = true;
            }

            ApplySettings(SelectedProject);
        }
        finally
        {
            _applying = false;
        }
    }

    private static WorkspaceProjectEntry CreateEntry(GitCheckout? checkout, ProjectObservation? project)
    {
        var path = checkout?.RelativePath ?? project!.Registration.CheckoutPath;
        var remote = checkout?.Remotes.FirstOrDefault(item => item.Name == "origin")
            ?? (checkout?.Remotes.Count == 1 ? checkout.Remotes[0] : null);
        var fullName = project?.Registration.LastKnownFullName ?? remote?.FullName;
        var group = fullName?.Split('/')[0] ?? "Local Git";
        var name = fullName?.Split('/')[^1] ?? (path == "." ? "Repository" : Path.GetFileName(path));
        return new(name, group, path, checkout, project);
    }

    private void ApplySettings(ProjectObservation? project)
    {
        if (project is null)
        {
            return;
        }

        var previous = _applying;
        _applying = true;
        try
        {
            var registration = project.Registration;
            var intake = registration.Intake;
            TargetBranch = registration.TargetBranchOverride ?? "";
            Interval = registration.IssueSyncIntervalSeconds.ToString(CultureInfo.InvariantCulture);
            ProjectConnection = Connections.FirstOrDefault(item => item.Connection.Id == registration.ConnectionId);
            AssigneeMode = intake.AssigneeMode;
            Assignees = IncludeMissing(project.Issues.Choices.Assignees.Select(item => new WorkspaceChoice(item.Id, item.Login)),
                intake.AssigneeId);
            SelectedAssignee = Assignees.FirstOrDefault(item => item.Id == intake.AssigneeId);
            var labels = project.Issues.Choices.Labels.Select(item => new WorkspaceChoice(item.Id, item.Name)).ToList();
            labels.AddRange(intake.RequiredLabelIds.Where(id => labels.All(item => item.Id != id))
                .Select(id => new WorkspaceChoice(id, $"Missing label #{id}")));
            Labels = labels.Select(item => new WorkspaceLabelOption(item.Id!.Value, item.Title,
                intake.RequiredLabelIds.Contains(item.Id.Value), SaveSettings)).ToArray();
            Milestones = [new(null, "Any milestone"), .. IncludeMissing(
                project.Issues.Choices.Milestones.Select(item => new WorkspaceChoice(item.Id, item.Title)), intake.MilestoneId),];
            SelectedMilestone = Milestones.FirstOrDefault(item => item.Id == intake.MilestoneId);
            GuidanceStatus = project.Guidance is { RevisionAvailable: true, } guidance
                ? $"{guidance.Branch} · {guidance.Revision}"
                : "Needs verification · " + (project.Guidance?.Revision ?? project.Diagnostic ?? "Target revision unavailable");
            IssueStatus = $"{project.Issues.State} · {project.Issues.FinishedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}"
                + (project.Issues.Diagnostic is { } message ? $" · {message}" : "");
        }
        finally
        {
            _applying = previous;
        }

        FilterIssues();
    }

    private static List<WorkspaceChoice> IncludeMissing(IEnumerable<WorkspaceChoice> values, long? id)
    {
        var list = values.ToList();
        if (id is not null && list.All(item => item.Id != id))
        {
            list.Add(new(id, $"Unavailable #{id}"));
        }

        return list;
    }

    private void FilterIssues()
    {
        FilterIssues(CandidatesOnly, NewestFirst);
    }

    private void FilterIssues(bool candidatesOnly, bool newestFirst)
    {
        var id = SelectedIssue?.Issue.Id;
        var issues = (SelectedProject?.Issues.Issues ?? []).Where(item => (!candidatesOnly || item.IsCandidate)
            && (IssueStateFilter == "All states" || item.Issue.State == IssueStateFilter)
            && (item.Issue.Title.Contains(Search, StringComparison.OrdinalIgnoreCase)
                || item.Issue.Number.ToString(CultureInfo.InvariantCulture).Contains(Search, StringComparison.Ordinal)));
        VisibleIssues = newestFirst ? issues.OrderByDescending(item => item.Issue.Number).ToArray()
            : issues.OrderBy(item => item.Issue.Number).ToArray();
        SelectedIssue = VisibleIssues.FirstOrDefault(item => item.Issue.Id == id);
    }

    private void SaveSettings()
    {
        if (_switching || _applying || SelectedProject is not { } project || ProjectConnection is not { } connection
            || !int.TryParse(Interval, CultureInfo.InvariantCulture, out var interval) || interval <= 0
            || (AssigneeMode == AssigneeMode.SpecificAccount && SelectedAssignee?.Id is null))
        {
            return;
        }

        var registration = project.Registration with
        {
            ConnectionId = connection.Connection.Id,
            TargetBranchOverride = TargetBranch,
            IssueSyncIntervalSeconds = interval,
            Intake = new(AssigneeMode, SelectedAssignee?.Id, Labels.Where(item => item.Selected).Select(item => item.Id).ToArray(),
                SelectedMilestone?.Id),
        };
        _settingsSave = SaveAfterAsync(_settingsSave, registration, _workspaceGeneration);
    }

    private async Task SaveAfterAsync(Task previous, ProjectRegistration registration, long generation)
    {
        await previous.ConfigureAwait(true);
        if (generation != _workspaceGeneration)
        {
            return;
        }

        await RunAsync(() => workspace.UpdateSettingsAsync(registration, CancellationToken.None)).ConfigureAwait(true);
    }
}