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

    [ObservableProperty]
    public partial string RootInput { get; set; } = "";

    [ObservableProperty]
    public partial string Title { get; set; } = "Workspace";

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string Token { get; set; } = "";

    [ObservableProperty]
    public partial bool AllowSessionOnly { get; set; }

    [ObservableProperty]
    public partial string CheckoutInput { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<GitRemote> Remotes { get; set; } = [];

    [ObservableProperty]
    public partial GitRemote? SelectedRemote { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ConnectionObservation> Connections { get; set; } = [];

    [ObservableProperty]
    public partial ConnectionObservation? SelectedConnection { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceProjectGroup> Groups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject))]
    public partial ProjectObservation? SelectedProject { get; set; }

    public bool HasProject
    {
        get
        {
            return SelectedProject is not null;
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

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _running = true;
        workspace.StateChanged += OnWorkspaceChanged;
        try
        {
            ApplyState();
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

#pragma warning disable RCS1231 // AsyncRelayCommand requires CancellationToken by value.
    [RelayCommand]
    private Task OpenWorkspaceAsync(CancellationToken cancellationToken)
    {
        return OpenCoreAsync(false, cancellationToken);
    }

    [RelayCommand]
    private Task CreateWorkspaceAsync(CancellationToken cancellationToken)
    {
        return OpenCoreAsync(true, cancellationToken);
    }

#pragma warning restore RCS1231
    private async Task OpenCoreAsync(bool create, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        try
        {
            await _settingsSave.ConfigureAwait(true);
            _workspaceGeneration++;
            var root = RootInput;
            await RunAsync(() => workspace.OpenAsync(root, create, cancellationToken)).ConfigureAwait(true);
            SelectedProject = null;
            ShowManagement = true;
            Remotes = [];
            SelectedRemote = null;
        }
        finally
        {
            _switching = false;
        }
    }

    [RelayCommand]
    private void ManageWorkspace()
    {
        ShowManagement = true;
    }

    [RelayCommand]
    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        var token = Token;
        Token = "";
        await RunAsync(() => workspace.ConnectAsync(token, AllowSessionOnly, null, cancellationToken)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        var token = Token;
        Token = "";
        if (SelectedConnection is not { } connection)
        {
            return;
        }

        await RunAsync(() => workspace.ConnectAsync(token, AllowSessionOnly, connection.Connection.Id, cancellationToken))
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private Task InspectCheckoutAsync(CancellationToken cancellationToken)
    {
        var generation = _workspaceGeneration;
        return RunAsync(async () =>
        {
            var result = await workspace.InspectCheckoutAsync(CheckoutInput, cancellationToken).ConfigureAwait(true);
            if (generation != _workspaceGeneration)
            {
                return;
            }

            Remotes = result.Remotes;
            SelectedRemote = result.Remotes.FirstOrDefault(item => item.Name == "origin")
                ?? (result.Remotes.Count == 1 ? result.Remotes[0] : null);
        });
    }

#pragma warning disable RCS1231 // AsyncRelayCommand requires CancellationToken by value.
    [RelayCommand]
    private Task RegisterAsync(CancellationToken cancellationToken)
    {
        return RegisterCoreAsync(false, cancellationToken);
    }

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
        SelectedProject = project;
        ShowManagement = false;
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
        var generation = _workspaceGeneration;
        return RunAsync(async () =>
        {
            var remote = SelectedRemote ?? throw new InvalidOperationException("Inspect the checkout and select a remote.");
            var connection = SelectedConnection ?? throw new InvalidOperationException("Select a connection.");
            var identity = await workspace.RegisterAsync(CheckoutInput, remote.Name, connection.Connection.Id, relink, cancellationToken)
                .ConfigureAwait(true);
            if (generation != _workspaceGeneration)
            {
                return;
            }

            ApplyState();
            SelectedProject = workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == identity);
            ShowManagement = false;
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        Status = "";
        try
        {
            await action().ConfigureAwait(true);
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
        var identity = SelectedProject?.Registration.Identity;
        _applying = true;
        try
        {
            IsOpen = state.Root is not null;
            Title = state.Root is { } root ? Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) : "Workspace";
            Connections = state.Connections;
            SelectedConnection = Connections.FirstOrDefault(item => item.Connection.Id == connectionId)
                ?? (Connections.Count > 0 ? Connections[0] : null);
            Groups = state.Projects.GroupBy(item => item.Registration.LastKnownOwnerId)
                .Select(group => new WorkspaceProjectGroup(group.First().Registration.LastKnownFullName.Split('/')[0], group.ToArray()))
                .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            SelectedProject = state.Projects.FirstOrDefault(item => item.Registration.Identity == identity);
            if (SelectedProject is null)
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