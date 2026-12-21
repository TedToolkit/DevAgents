using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Desktop;

[Transient]
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Activated by generated dependency injection registration.")]
internal sealed partial class WorkspaceViewModel : ObservableObject
{
    private readonly IAgentService _workflow;

    private readonly IRepositoryService _repositories;

    private readonly IIssueService _issues;

    private readonly IRuntimeService _runtime;

    private readonly IEngineeringToolsService _engineeringTools;

    private bool _applyingState;

    private bool _stopping;

    private Task? _preferenceSave;

    private long _chatGeneration;

    private string? _chatDirectory;

    public WorkspaceViewModel(IAgentService workflow, IRepositoryService repositories, IIssueService issues,
        IRuntimeService runtime, IEngineeringToolsService engineeringTools, IWorkspaceService workspace)
    {
        _workflow = workflow;
        _repositories = repositories;
        _issues = issues;
        _runtime = runtime;
        _engineeringTools = engineeringTools;
        Browser = new(workspace);
        Browser.ContextChanging += (_, _) =>
        {
            ShowRepository = false;
            ShowReviews = false;
            ResetChatScope();
        };
        Browser.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(Browser.ActiveDirectory) || string.Equals(_chatDirectory, Browser.ActiveDirectory,
                    StringComparison.Ordinal))
            {
                return;
            }

            _chatDirectory = Browser.ActiveDirectory;
            ResetChatScope();
        };
        ApiAddress = repositories.DefaultApiAddress(Platform);
        ApplyState(runtime.State);
        RefreshEngineeringTools();
    }

    public WorkspaceBrowserViewModel Browser { get; }

    [ObservableProperty]
    public partial RepositoryPlatform Platform { get; set; } = RepositoryPlatform.GitHub;

    [ObservableProperty]
    public partial string ApiAddress { get; set; } = "";

    [ObservableProperty]
    public partial string Project { get; set; } = "";

    [ObservableProperty]
    public partial string CredentialVariable { get; set; } = "";

    [ObservableProperty]
    public partial string ConnectionStatus { get; set; } = "Not checked";

    [ObservableProperty]
    public partial string RepositoryStatus { get; set; } = "No repository inspected.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkspaceTitle))]
    public partial string WorkspaceDirectory { get; set; } = Environment.CurrentDirectory;

    [ObservableProperty]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    public partial string RunStatus { get; set; } = "Idle";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutput))]
    public partial string Output { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueStatus))]
    public partial string IssueStatus { get; set; } = "";

    public bool HasIssueStatus
    {
        get
        {
            return !string.IsNullOrWhiteSpace(IssueStatus);
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeOption> ModelOptions { get; set; } = [];

    [ObservableProperty]
    public partial RuntimeOption? SelectedModel { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeOption> EffortOptions { get; set; } = [];

    [ObservableProperty]
    public partial RuntimeOption? SelectedEffort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    public partial bool IsRuntimeBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    public partial bool IsCheckingRuntime { get; set; } = true;

    public bool CanRefreshRuntime
    {
        get
        {
            return !IsRuntimeBusy && !IsCheckingRuntime;
        }
    }

    [ObservableProperty]
    public partial bool CanSignIn { get; set; }

    [ObservableProperty]
    public partial string UsageStatus { get; set; } = "Unknown";

    [ObservableProperty]
    public partial string UsageTooltip { get; set; } = "Quota not checked.";

    [ObservableProperty]
    public partial string DispatchStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool CanRun { get; set; }

    [ObservableProperty]
    public partial string AccountStatus { get; set; } = "Not checked";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountDiagnostic))]
    public partial string? AccountDiagnostic { get; set; }

    [ObservableProperty]
    public partial string SignInStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSignInUri))]
    public partial Uri? SignInUri { get; set; }

    public bool HasAccountDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AccountDiagnostic);
        }
    }

    public bool HasSignInUri
    {
        get
        {
            return SignInUri is not null;
        }
    }

    [ObservableProperty]
    public partial string PassengerStatus { get; set; } = "Not checked";

    [ObservableProperty]
    public partial string PassengerLocation { get; set; } = "";

    [ObservableProperty]
    public partial string UsageObserved { get; set; } = "Unknown";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsageWindows))]
    public partial IReadOnlyList<RuntimeUsageRow> UsageWindows { get; set; } = [];

    public bool HasUsageWindows
    {
        get
        {
            return UsageWindows.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NavigationWidth))]
    public partial bool ShowNavigation { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks))]
    public partial bool ShowRepository { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks))]
    public partial bool ShowReviews { get; set; }

    [ObservableProperty]
    public partial bool ShowCanvas { get; set; }

    public bool ShowTasks
    {
        get
        {
            return !ShowRepository && !ShowReviews;
        }
    }

    [ObservableProperty]
    public partial string CatalogStatus { get; set; } = "Model catalog · Unknown";

    public GridLength NavigationWidth
    {
        get
        {
            return new(ShowNavigation ? 216 : 0);
        }
    }

    public string WorkspaceTitle
    {
        get
        {
            var directory = WorkspaceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.IsNullOrWhiteSpace(directory) ? "Local workspace" : Path.GetFileName(directory);
        }
    }

    public bool HasOutput
    {
        get
        {
            return Output.Length > 0;
        }
    }

    [RelayCommand]
    private void ToggleNavigation()
    {
        ShowNavigation = !ShowNavigation;
    }

    [RelayCommand]
    private void OpenTasks()
    {
        ShowRepository = false;
        ShowReviews = false;
        Browser.ManageWorkspaceCommand.Execute(null);
    }

    [RelayCommand]
    private void OpenRepository()
    {
        ShowReviews = false;
        ShowRepository = true;
    }

    [RelayCommand]
    private void OpenReviews()
    {
        ShowRepository = false;
        ShowReviews = true;
    }

    [RelayCommand]
    private void OpenList()
    {
        ShowCanvas = false;
    }

    [RelayCommand]
    private void OpenCanvas()
    {
        ShowCanvas = true;
    }

    public IReadOnlyList<RepositoryPlatform> Platforms { get; } = Enum.GetValues<RepositoryPlatform>();

    partial void OnPlatformChanged(RepositoryPlatform value)
    {
        ApiAddress = _repositories.DefaultApiAddress(value);
    }

    partial void OnSelectedModelChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(value.Id, null);
        }
    }

    partial void OnSelectedEffortChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(SelectedModel?.Id, value.Id);
        }
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _runtime.Changed += RuntimeChanged;
        try
        {
            await Task.Run(() => _runtime.MonitorAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Window lifetime cancellation.
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            Dispatcher.UIThread.Post(ReportRuntimeCheckFailure);
        }
        finally
        {
            _runtime.Changed -= RuntimeChanged;
        }
    }

    public async Task StopAsync()
    {
        _stopping = true;
        var commands = new IAsyncRelayCommand[]
        {
            CheckConnectionCommand, SignInCommand, InspectRepositoryCommand, AnalyzeCommand, CreateIssueCommand,
        };
        foreach (var command in commands)
        {
            command.Cancel();
        }

        var tasks = commands.Select(command => command.ExecutionTask).Append(_preferenceSave).OfType<Task>();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // All command tasks are settled by WhenAll.
        }
    }

    private void RuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => ApplyState(_runtime.State));
    }

    private void ApplyState(RuntimeSettingsState state)
    {
        _applyingState = true;
        try
        {
            var snapshot = state.Snapshot;
            AccountStatus = snapshot.Connection switch
            {
                RuntimeConnection.Unknown => "Checking Codex...",
                RuntimeConnection.Connected => $"Connected · {snapshot.Plan ?? "Unknown plan"}",
                RuntimeConnection.SignInRequired => "Sign in required",
                RuntimeConnection.UnsupportedAuthentication => "ChatGPT subscription sign-in required",
                RuntimeConnection.MissingRuntime => "Runtime unavailable",
                _ => "Connection failed",
            };
            ConnectionStatus = $"{snapshot.Runtime} · {AccountStatus}";
            AccountDiagnostic = snapshot.Diagnostic;
            if (snapshot.Connection != RuntimeConnection.Unknown)
            {
                IsCheckingRuntime = false;
            }

            CanSignIn = snapshot.Connection is RuntimeConnection.SignInRequired
                or RuntimeConnection.UnsupportedAuthentication or RuntimeConnection.Failed;
            CatalogStatus = $"Model catalog · {snapshot.CatalogState} · {snapshot.Models.Count} selectable";
            var models = new List<RuntimeOption>() { new(null, "Runtime default"), };
            models.AddRange(snapshot.Models.Select(model => new RuntimeOption(model.Id, model.DisplayName)));
            if (state.Preference.ModelId is { } saved && models.All(model => model.Id != saved))
            {
                models.Add(new RuntimeOption(saved, $"{saved} (Unavailable)"));
            }

            ModelOptions = models;
            SelectedModel = models.FirstOrDefault(model => model.Id == state.Preference.ModelId);
            ApplyEfforts(snapshot, state.Preference);
            var percentages = snapshot.Usage.Windows.Select(window => window.UsedPercent is { } used ? $"{used:0.#}%" : "Unknown");
            UsageStatus = $"Codex · {snapshot.Usage.State} · {string.Join(" · ", percentages)}";
            var observed = snapshot.Usage.ObservedAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            UsageObserved = $"{snapshot.Usage.State} · Last checked {observed ?? "Unknown"}";
            UsageWindows = snapshot.Usage.Windows.Select(FormatWindow).ToArray();
            UsageTooltip = string.Join(Environment.NewLine,
                UsageWindows.Select(row => $"{row.Name} · {row.Percentage} · {row.Detail}").Append(UsageObserved));
            DispatchStatus = state.PreferenceError ?? state.DispatchDiagnostic ?? "Included subscription execution available.";
            CanRun = state.CanRunManually;
        }
        finally
        {
            _applyingState = false;
        }
    }

    private void ApplyEfforts(RuntimeSnapshot snapshot, RuntimePreference preference)
    {
        var model = preference.ModelId is null ? snapshot.Models.FirstOrDefault(item => item.IsDefault)
            : snapshot.Models.FirstOrDefault(item => item.Id == preference.ModelId);
        var efforts = new List<RuntimeOption>() { new(null, "Runtime default"), };
        if (model is not null)
        {
            efforts.AddRange(model.ReasoningEfforts.Select(value => new RuntimeOption(value, value)));
        }

        if (preference.ReasoningEffort is { } saved && efforts.All(effort => effort.Id != saved))
        {
            efforts.Add(new RuntimeOption(saved, $"{saved} (Unavailable)"));
        }

        EffortOptions = efforts;
        SelectedEffort = efforts.FirstOrDefault(effort => effort.Id == preference.ReasoningEffort);
    }

    private static RuntimeUsageRow FormatWindow(UsageWindow window)
    {
        var used = window.UsedPercent?.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);
        var duration = window.DurationMinutes is { } minutes ? $"{minutes} min" : "Unknown duration";
        var reset = window.ResetsAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) ?? "Unknown";
        return new(window.Name, used is null ? "Unknown" : used + "% used", window.UsedPercent ?? 0,
            used is not null, $"{duration} · Resets {reset}");
    }

    private async Task SavePreferenceAsync(string? model, string? effort)
    {
        IsRuntimeBusy = true;
        try
        {
            ApplyState(await _runtime.SetPreferenceAsync(new RuntimePreference(RuntimeKind.Codex, model, effort), CancellationToken.None)
                .ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            DispatchStatus = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    [RelayCommand]
    private void RefreshEngineeringTools()
    {
        var passenger = _engineeringTools.InspectPassenger();
        PassengerStatus = passenger.Available ? "Available" : "Missing";
        PassengerLocation = passenger.ExecutablePath ?? "No Passenger executable detected. Install Passenger or configure its executable.";
    }

    [RelayCommand]
    private async Task CheckConnectionAsync(CancellationToken cancellationToken)
    {
        IsCheckingRuntime = true;
        IsRuntimeBusy = true;
        try
        {
            var state = await Task.Run(() => _runtime.RefreshAsync(cancellationToken), cancellationToken).ConfigureAwait(true);
            ApplyState(state);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The next refresh supplies current state.
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            ReportRuntimeCheckFailure();
        }
        finally
        {
            IsCheckingRuntime = false;
            IsRuntimeBusy = false;
        }
    }

    private void ReportRuntimeCheckFailure()
    {
        IsCheckingRuntime = false;
        AccountStatus = "Connection failed";
        ConnectionStatus = "Codex · Connection failed";
        AccountDiagnostic = "Could not complete the runtime check. Refresh to try again.";
        DispatchStatus = AccountDiagnostic;
        CanRun = false;
        CanSignIn = false;
    }

    private static bool IsRuntimeCheckFailure(Exception exception)
    {
        return exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or NotSupportedException or TimeoutException
            or OperationCanceledException;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        IsRuntimeBusy = true;
        SignInStatus = "Starting Codex sign-in...";
        try
        {
            var browser = new Progress<Uri>(uri =>
            {
                if (cancellationToken.IsCancellationRequested || !SignInCommand.IsRunning)
                {
                    return;
                }

                SignInUri = uri;
                OpenSignInBrowser();
            });
            ApplyState(await _runtime.SignInAsync(browser, cancellationToken).ConfigureAwait(true));
        }
        catch (OperationCanceledException)
        {
            if (!_stopping)
            {
                ApplyState(await _runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true));
            }
        }
        finally
        {
            SignInUri = null;
            SignInStatus = "";
            IsRuntimeBusy = false;
        }
    }

    [RelayCommand]
    private void OpenSignInBrowser()
    {
        if (SignInUri is not { } uri)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true, });
            SignInStatus = "Continue signing in with ChatGPT in your browser.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SignInStatus = "Could not open the browser. Use Open browser to retry or cancel sign-in.";
        }
    }

    [RelayCommand]
    private async Task InspectRepositoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            var repository = await _repositories.InspectAsync(Platform, ApiAddress, Project, CredentialVariable, cancellationToken)
                .ConfigureAwait(true);
            RepositoryStatus = $"{repository.Name} ({repository.DefaultBranch})";
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or OperationCanceledException)
        {
            RepositoryStatus = exception.Message;
        }
    }

    private void ResetChatScope()
    {
        _chatGeneration++;
        AnalyzeCommand.Cancel();
        CreateIssueCommand.Cancel();
        Prompt = "";
        Output = "";
        IssueStatus = "";
        RunStatus = "Idle";
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        if (!Browser.IsOpen)
        {
            RunStatus = "Open a workspace first.";
            return;
        }

        var generation = _chatGeneration;
        RunStatus = "Running";
        Output = "";
        var receiving = true;
        var progress = new Progress<AgentRunEvent>(item =>
        {
            if (!receiving || generation != _chatGeneration || item.Text is not { } text)
            {
                return;
            }

            Output += text;
        });
        try
        {
            var directory = Browser.ResolveActiveDirectory();
            var result = await _workflow.AnalyzeAsync(directory, Prompt, progress, cancellationToken).ConfigureAwait(true);
            if (generation != _chatGeneration)
            {
                return;
            }

            receiving = false;
            Output = result.FinalResponse ?? result.Diagnostic ?? "";
            RunStatus = $"Turn {result.Status} · {result.ToolCalls.Count} MCP calls";
        }
        catch (OperationCanceledException)
        {
            if (generation != _chatGeneration)
            {
                return;
            }

            RunStatus = cancellationToken.IsCancellationRequested ? "Canceled" : "Timed out";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            if (generation != _chatGeneration)
            {
                return;
            }

            Output = exception.Message;
            RunStatus = "Failed";
        }
        finally
        {
            receiving = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task CreateIssueAsync(CancellationToken cancellationToken)
    {
        if (!Browser.IsOpen)
        {
            IssueStatus = "Open a workspace first.";
            return;
        }

        var generation = _chatGeneration;
        IssueStatus = "Planning issue...";
        try
        {
            var repository = new RepositoryReference(Platform, new Uri(ApiAddress, UriKind.Absolute), Project, CredentialVariable);
            var directory = Browser.ResolveActiveDirectory();
            var result = await _issues.CreateAsync(repository, directory, Prompt, cancellationToken).ConfigureAwait(true);
            if (generation != _chatGeneration)
            {
                return;
            }

            IssueStatus = $"{(result.Created ? "Created" : "Reused")} #{result.Issue.Number}: {result.Issue.Title}";
            Output = $"{result.Issue.WebUrl}\n\n{result.Issue.Body}";
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or System.Text.Json.JsonException or OperationCanceledException)
        {
            if (generation != _chatGeneration)
            {
                return;
            }

            IssueStatus = exception.Message;
        }
    }
}