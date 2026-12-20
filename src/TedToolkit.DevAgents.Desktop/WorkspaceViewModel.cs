using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts;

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

    private bool _applyingState;

    public WorkspaceViewModel(IAgentService workflow, IRepositoryService repositories, IIssueService issues, IRuntimeService runtime)
    {
        _workflow = workflow;
        _repositories = repositories;
        _issues = issues;
        _runtime = runtime;
        ApiAddress = repositories.DefaultApiAddress(Platform);
        ApplyState(runtime.State);
    }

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
    public partial string WorkspaceDirectory { get; set; } = Environment.CurrentDirectory;

    [ObservableProperty]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    public partial string RunStatus { get; set; } = "Idle";

    [ObservableProperty]
    public partial string Output { get; set; } = "";

    [ObservableProperty]
    public partial string IssueStatus { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeOption> ModelOptions { get; set; } = [];

    [ObservableProperty]
    public partial RuntimeOption? SelectedModel { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeOption> EffortOptions { get; set; } = [];

    [ObservableProperty]
    public partial RuntimeOption? SelectedEffort { get; set; }

    [ObservableProperty]
    public partial bool IsRuntimeBusy { get; set; }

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
    public partial IReadOnlyList<string> UsageDetails { get; set; } = [];

    public IReadOnlyList<RepositoryPlatform> Platforms { get; } = Enum.GetValues<RepositoryPlatform>();

    partial void OnPlatformChanged(RepositoryPlatform value)
    {
        ApiAddress = _repositories.DefaultApiAddress(value);
    }

    partial void OnSelectedModelChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _ = SavePreferenceAsync(value.Id, null);
        }
    }

    partial void OnSelectedEffortChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _ = SavePreferenceAsync(SelectedModel?.Id, value.Id);
        }
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _runtime.Changed += RuntimeChanged;
        try
        {
            await _runtime.MonitorAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Window lifetime cancellation.
        }
        finally
        {
            _runtime.Changed -= RuntimeChanged;
        }
    }

    private void RuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => ApplyState(args.State));
    }

    private void ApplyState(RuntimeSettingsState state)
    {
        _applyingState = true;
        try
        {
            var snapshot = state.Snapshot;
            ConnectionStatus = $"{snapshot.Runtime} · {snapshot.Connection} · {snapshot.Plan ?? "Unknown plan"} · "
                + $"Passenger {(snapshot.PassengerAvailable ? "available" : "missing")}";
            CanSignIn = snapshot.Connection is RuntimeConnection.SignInRequired or RuntimeConnection.UnsupportedAuthentication;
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
            UsageDetails = snapshot.Usage.Windows.Select(FormatWindow).Append(
                $"Observed: {snapshot.Usage.ObservedAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) ?? "Unknown"}")
                .ToArray();
            UsageTooltip = string.Join(Environment.NewLine, UsageDetails);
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

    private static string FormatWindow(UsageWindow window)
    {
        var used = window.UsedPercent?.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);
        var duration = window.DurationMinutes is { } minutes ? $"{minutes} min" : "Unknown duration";
        var reset = window.ResetsAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) ?? "Unknown";
        return $"{window.Name} · {(used is null ? "Unknown usage" : used + "% used")} · {duration} · Resets {reset}";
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
    private async Task CheckConnectionAsync(CancellationToken cancellationToken)
    {
        IsRuntimeBusy = true;
        try
        {
            ApplyState(await _runtime.RefreshAsync(cancellationToken).ConfigureAwait(true));
        }
        catch (OperationCanceledException)
        {
            // The next refresh supplies current state.
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        IsRuntimeBusy = true;
        try
        {
            var browser = new Progress<Uri>(uri =>
            {
                try
                {
                    using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true, });
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    ConnectionStatus = "Could not open the native browser login. Cancel the attempt and retry.";
                }
            });
            ApplyState(await _runtime.SignInAsync(browser, cancellationToken).ConfigureAwait(true));
        }
        catch (OperationCanceledException)
        {
            ApplyState(await _runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true));
        }
        finally
        {
            IsRuntimeBusy = false;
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

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        RunStatus = "Running";
        Output = "";
        var receiving = true;
        var progress = new Progress<AgentRunEvent>(item =>
        {
            if (!receiving || item.Text is not { } text)
            {
                return;
            }

            Output += text;
        });
        try
        {
            var result = await _workflow.AnalyzeAsync(WorkspaceDirectory, Prompt, progress, cancellationToken).ConfigureAwait(true);
            receiving = false;
            Output = result.FinalResponse ?? result.Diagnostic ?? "";
            RunStatus = $"Turn {result.Status} · {result.ToolCalls.Count} MCP calls";
        }
        catch (OperationCanceledException)
        {
            RunStatus = cancellationToken.IsCancellationRequested ? "Canceled" : "Timed out";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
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
        IssueStatus = "Planning issue...";
        try
        {
            var repository = new RepositoryReference(Platform, new Uri(ApiAddress, UriKind.Absolute), Project, CredentialVariable);
            var result = await _issues.CreateAsync(repository, WorkspaceDirectory, Prompt, cancellationToken).ConfigureAwait(true);
            IssueStatus = $"{(result.Created ? "Created" : "Reused")} #{result.Issue.Number}: {result.Issue.Title}";
            Output = $"{result.Issue.WebUrl}\n\n{result.Issue.Body}";
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or System.Text.Json.JsonException or OperationCanceledException)
        {
            IssueStatus = exception.Message;
        }
    }
}