// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Desktop.Models;
using TedToolkit.DevAgents.Desktop.Services;

namespace TedToolkit.DevAgents.Desktop.ViewModels;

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

    private readonly IAppearanceService _appearance;

    private bool _applyingState;

    private bool _applyingAppearance;

    private bool _hasCustomRunStatus;

    private bool _hasInspectedRepository;

    private bool _stopping;

    private Task? _preferenceSave;

    private Task? _appearanceSave;

    private long _chatGeneration;

    private string? _chatDirectory;

    public WorkspaceViewModel(IAgentService workflow, IRepositoryService repositories, IIssueService issues,
        IRuntimeService runtime, IEngineeringToolsService engineeringTools, IWorkspaceService workspace,
        IAppearanceService appearance, ITaskService? tasks = null)
    {
        _workflow = workflow;
        _repositories = repositories;
        _issues = issues;
        _runtime = runtime;
        _engineeringTools = engineeringTools;
        _appearance = appearance;
        TedToolkit.Localizations.LocalizationSettings.Culture = appearance.State.ResolvedCulture;
        Browser = new(workspace, tasks: tasks);
        Browser.ContextChanging += (_, _) =>
        {
            ClearSecondaryViews();
            ResetChatScope();
        };
        Browser.NavigationActivated += (_, _) => ClearSecondaryViews();
        Browser.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(Browser.SelectedGroup) or nameof(Browser.SelectedEntry)
                or nameof(Browser.Groups) or nameof(Browser.Title) or nameof(Browser.IsOpen))
            {
                OnPropertyChanged(nameof(HeaderBreadcrumbs));
            }

            if (args.PropertyName != nameof(Browser.ActiveDirectory) || string.Equals(_chatDirectory, Browser.ActiveDirectory,
                    StringComparison.Ordinal))
            {
                return;
            }

            _chatDirectory = Browser.ActiveDirectory;
            ResetChatScope();
        };
        ApiAddress = repositories.DefaultApiAddress(Platform);
        ApplyAppearanceState(appearance.State);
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
    public partial string ConnectionStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    public partial string RepositoryStatus { get; set; } = Localization.Repository.NoRepositoryInspected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkspaceTitle))]
    public partial string WorkspaceDirectory { get; set; } = Environment.CurrentDirectory;

    [ObservableProperty]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    public partial string RunStatus { get; set; } = Localization.Common.Idle;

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
    public partial string UsageStatus { get; set; } = Localization.Common.Unknown;

    [ObservableProperty]
    public partial string UsageTooltip { get; set; } = Localization.StatusBar.QuotaNotChecked;

    [ObservableProperty]
    public partial string DispatchStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool CanRun { get; set; }

    [ObservableProperty]
    public partial string AccountStatus { get; set; } = Localization.Common.NotChecked;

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
    public partial string PassengerStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    public partial string PassengerLocation { get; set; } = "";

    [ObservableProperty]
    public partial string UsageObserved { get; set; } = Localization.Common.Unknown;

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<AppearanceLanguage>> LanguageOptions { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<AppearanceLanguage>? SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<AppearanceTheme>> ThemeOptions { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<AppearanceTheme>? SelectedTheme { get; set; }

    [ObservableProperty]
    public partial bool IsAppearanceBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAppearanceStatus))]
    public partial string? AppearanceStatus { get; set; }

    public bool HasAppearanceStatus
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AppearanceStatus);
        }
    }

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
    public partial bool ShowNavigation { get; set; } = true;

    [ObservableProperty]
    public partial double NavigationPaneLength { get; set; } = 270;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks))]
    [NotifyPropertyChangedFor(nameof(HeaderBreadcrumbs))]
    public partial bool ShowRepository { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTasks))]
    [NotifyPropertyChangedFor(nameof(HeaderBreadcrumbs))]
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

    public void ResizeNavigation(double delta)
    {
        NavigationPaneLength = Math.Clamp(NavigationPaneLength + delta, 180, 520);
    }

    public string WorkspaceTitle
    {
        get
        {
            var directory = WorkspaceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.IsNullOrWhiteSpace(directory) ? Localization.Workspace.LocalWorkspace : Path.GetFileName(directory);
        }
    }

    public bool HasOutput
    {
        get
        {
            return Output.Length > 0;
        }
    }

    public IReadOnlyList<WorkspaceBreadcrumb> HeaderBreadcrumbs
    {
        get
        {
            if (!Browser.IsOpen)
            {
                return [];
            }

            var crumbs = new List<(string Label, Action? Action)>();
            if (Browser.SelectedGroup is { } selectedGroup)
            {
                foreach (var ancestor in Browser.GetAncestorGroups(selectedGroup))
                {
                    crumbs.Add((ancestor.Name, () =>
                    {
                        ClearSecondaryViews();
                        Browser.SelectGroupCommand.Execute(ancestor);
                    }
                    ));
                }
            }

            if (Browser.SelectedEntry is { } entry)
            {
                crumbs.Add((entry.DisplayName, () =>
                {
                    ClearSecondaryViews();
                    Browser.SelectEntryCommand.Execute(entry);
                }
                ));
            }

            if (ShowReviews)
            {
                crumbs.Add((Localization.Nav.Reviews, null));
            }
            else if (ShowRepository)
            {
                crumbs.Add((Localization.Menu.Repository, null));
            }

            if (crumbs.Count == 0)
            {
                return [];
            }

            return crumbs.Select((item, index) => new WorkspaceBreadcrumb(item.Label,
                index == crumbs.Count - 1 || item.Action is null ? null : new RelayCommand(item.Action))).ToArray();
        }
    }

    [RelayCommand]
    private void ToggleNavigation()
    {
        ShowNavigation = !ShowNavigation;
    }

    [RelayCommand]
    private void OpenWorkspaceHome()
    {
        ClearSecondaryViews();
        Browser.ManageWorkspaceCommand.Execute(null);
    }

    [RelayCommand]
    private void OpenTasks()
    {
        ClearSecondaryViews();
    }

    private void ClearSecondaryViews()
    {
        ShowRepository = false;
        ShowReviews = false;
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

    partial void OnSelectedLanguageChanged(LocalizedOption<AppearanceLanguage>? value)
    {
        if (!_applyingAppearance && value is not null)
        {
            _appearanceSave = SaveAppearancePreferenceAsync(value.Value, SelectedTheme?.Value ?? _appearance.State.Preference.Theme);
        }
    }

    partial void OnSelectedThemeChanged(LocalizedOption<AppearanceTheme>? value)
    {
        if (!_applyingAppearance && value is not null)
        {
            _appearanceSave = SaveAppearancePreferenceAsync(SelectedLanguage?.Value ?? _appearance.State.Preference.Language, value.Value);
        }
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _runtime.Changed += RuntimeChanged;
        _appearance.Changed += AppearanceChanged;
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
            _appearance.Changed -= AppearanceChanged;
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

        var tasks = commands.Select(command => command.ExecutionTask).Append(_preferenceSave).Append(_appearanceSave).OfType<Task>();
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

    private void AppearanceChanged(object? sender, AppearanceStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => ApplyAppearanceState(args.State));
    }

    private void ApplyAppearanceState(AppearanceSettingsState state)
    {
        var previousCulture = TedToolkit.Localizations.LocalizationSettings.Culture;
        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, state);
        _applyingAppearance = true;
        try
        {
            var languages = new LocalizedOption<AppearanceLanguage>[]
            {
                new(AppearanceLanguage.System, Localization.Appearance.LanguageSystem),
                new(AppearanceLanguage.English, Localization.Appearance.LanguageEnglish),
                new(AppearanceLanguage.German, Localization.Appearance.LanguageGerman),
                new(AppearanceLanguage.Spanish, Localization.Appearance.LanguageSpanish),
                new(AppearanceLanguage.French, Localization.Appearance.LanguageFrench),
                new(AppearanceLanguage.Italian, Localization.Appearance.LanguageItalian),
                new(AppearanceLanguage.Japanese, Localization.Appearance.LanguageJapanese),
                new(AppearanceLanguage.Dutch, Localization.Appearance.LanguageDutch),
                new(AppearanceLanguage.Portuguese, Localization.Appearance.LanguagePortuguese),
                new(AppearanceLanguage.Russian, Localization.Appearance.LanguageRussian),
                new(AppearanceLanguage.SimplifiedChinese, Localization.Appearance.LanguageSimplifiedChinese),
            };
            LanguageOptions = languages;
            SelectedLanguage = languages.FirstOrDefault(item => item.Value == state.Preference.Language);

            var themes = new LocalizedOption<AppearanceTheme>[]
            {
                new(AppearanceTheme.System, Localization.Appearance.ThemeSystem),
                new(AppearanceTheme.Light, Localization.Appearance.ThemeLight),
                new(AppearanceTheme.Dark, Localization.Appearance.ThemeDark),
            };
            ThemeOptions = themes;
            SelectedTheme = themes.FirstOrDefault(item => item.Value == state.Preference.Theme);
            AppearanceStatus = LocalizeAppearanceError(state.PreferenceError);
        }
        finally
        {
            _applyingAppearance = false;
        }

        if (string.Equals(previousCulture, state.ResolvedCulture, StringComparison.Ordinal))
        {
            return;
        }

        if (!_hasCustomRunStatus)
        {
            RunStatus = Localization.Common.Idle;
        }

        if (!_hasInspectedRepository)
        {
            RepositoryStatus = Localization.Repository.NoRepositoryInspected;
        }

        OnPropertyChanged(nameof(WorkspaceTitle));
        ApplyState(_runtime.State);
        RefreshEngineeringTools();
        Browser.RefreshLocalization();
        OnPropertyChanged(nameof(HeaderBreadcrumbs));
    }

    private static string? LocalizeAppearanceError(string? error)
    {
        return error switch
        {
            null => null,
            "Could not read appearance settings. Select a preference to recover." => Localization.Appearance.ReadError,
            "Could not save appearance settings. Retry the selection." => Localization.Appearance.SaveError,
            "The selected appearance preference is invalid." => Localization.Appearance.InvalidError,
            _ => error,
        };
    }

    private async Task SaveAppearancePreferenceAsync(AppearanceLanguage language, AppearanceTheme theme)
    {
        IsAppearanceBusy = true;
        try
        {
            var state = await _appearance.SetPreferenceAsync(new AppearancePreference(language, theme), CancellationToken.None)
                .ConfigureAwait(true);
            ApplyAppearanceState(state);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            AppearanceStatus = exception.Message;
        }
        finally
        {
            IsAppearanceBusy = false;
        }
    }

    private void ApplyState(RuntimeSettingsState state)
    {
        _applyingState = true;
        try
        {
            var snapshot = state.Snapshot;
            AccountStatus = snapshot.Connection switch
            {
                RuntimeConnection.Unknown => Localization.Agents.CheckingCodex,
                RuntimeConnection.Connected => Localization.Agents.ConnectedPlan(snapshot.Plan ?? Localization.Agents.UnknownPlan),
                RuntimeConnection.SignInRequired => Localization.Agents.SignInRequired,
                RuntimeConnection.UnsupportedAuthentication => Localization.Agents.UnsupportedAuth,
                RuntimeConnection.MissingRuntime => Localization.Agents.RuntimeUnavailable,
                _ => Localization.Agents.ConnectionFailed,
            };
            ConnectionStatus = Localization.Agents.ConnectionStatusFormat(snapshot.Runtime.ToString(), AccountStatus);
            AccountDiagnostic = snapshot.Diagnostic;
            if (snapshot.Connection != RuntimeConnection.Unknown)
            {
                IsCheckingRuntime = false;
            }

            CanSignIn = snapshot.Connection is RuntimeConnection.SignInRequired
                or RuntimeConnection.UnsupportedAuthentication or RuntimeConnection.Failed;
            CatalogStatus = Localization.Agents.CatalogStatus(snapshot.CatalogState.ToString(),
                snapshot.Models.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
            var models = new List<RuntimeOption>() { new(null, Localization.Agents.RuntimeDefault), };
            models.AddRange(snapshot.Models.Select(model => new RuntimeOption(model.Id, model.DisplayName)));
            if (state.Preference.ModelId is { } saved && models.All(model => model.Id != saved))
            {
                models.Add(new RuntimeOption(saved, Localization.Agents.OptionUnavailable(saved)));
            }

            ModelOptions = models;
            SelectedModel = models.FirstOrDefault(model => model.Id == state.Preference.ModelId);
            ApplyEfforts(snapshot, state.Preference);
            var percentages = snapshot.Usage.Windows.Select(
                window => window.UsedPercent is { } used ? $"{used:0.#}%" : Localization.Common.Unknown);
            UsageStatus = Localization.Agents.UsageStatus(snapshot.Usage.State.ToString(), string.Join(" · ", percentages));
            var observed = snapshot.Usage.ObservedAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            UsageObserved = Localization.Agents.UsageObserved(snapshot.Usage.State.ToString(), observed ?? Localization.Common.Unknown);
            UsageWindows = snapshot.Usage.Windows.Select(FormatWindow).ToArray();
            UsageTooltip = string.Join(Environment.NewLine,
                UsageWindows.Select(row => $"{row.Name} · {row.Percentage} · {row.Detail}").Append(UsageObserved));
            DispatchStatus = state.PreferenceError ?? state.DispatchDiagnostic ?? Localization.Agents.DispatchAvailable;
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
        var efforts = new List<RuntimeOption>() { new(null, Localization.Agents.RuntimeDefault), };
        if (model is not null)
        {
            efforts.AddRange(model.ReasoningEfforts.Select(value => new RuntimeOption(value, value)));
        }

        if (preference.ReasoningEffort is { } saved && efforts.All(effort => effort.Id != saved))
        {
            efforts.Add(new RuntimeOption(saved, Localization.Agents.OptionUnavailable(saved)));
        }

        EffortOptions = efforts;
        SelectedEffort = efforts.FirstOrDefault(effort => effort.Id == preference.ReasoningEffort);
    }

    private static RuntimeUsageRow FormatWindow(UsageWindow window)
    {
        var used = window.UsedPercent?.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);
        var duration = window.DurationMinutes is { } minutes
            ? Localization.Agents.DurationMinutes(minutes.ToString(System.Globalization.CultureInfo.CurrentCulture))
            : Localization.Agents.UnknownDuration;
        var reset = window.ResetsAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture)
            ?? Localization.Common.Unknown;
        return new(window.Name, used is null ? Localization.Common.Unknown : Localization.Agents.UsageUsed(used), window.UsedPercent ?? 0,
            used is not null, Localization.Agents.UsageWindowDetail(duration, reset));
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
        PassengerStatus = passenger.Available ? Localization.Common.Available : Localization.Common.Missing;
        PassengerLocation = passenger.ExecutablePath ?? Localization.EngineeringTools.PassengerMissing;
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
        AccountStatus = Localization.Agents.ConnectionFailed;
        ConnectionStatus = Localization.Agents.ConnectionStatusFormat(nameof(RuntimeKind.Codex), AccountStatus);
        AccountDiagnostic = Localization.Agents.CheckFailureDiagnostic;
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
        SignInStatus = Localization.Agents.StartingSignIn;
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
            SignInStatus = Localization.Agents.ContinueSignInInBrowser;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SignInStatus = Localization.Agents.OpenBrowserFailed;
        }
    }

    [RelayCommand]
    private async Task InspectRepositoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            var repository = await _repositories.InspectAsync(Platform, ApiAddress, Project, CredentialVariable, cancellationToken)
                .ConfigureAwait(true);
            _hasInspectedRepository = true;
            RepositoryStatus = Localization.Repository.Summary(repository.Name, repository.DefaultBranch);
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or OperationCanceledException)
        {
            _hasInspectedRepository = true;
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
        _hasCustomRunStatus = false;
        RunStatus = Localization.Common.Idle;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        if (!Browser.IsOpen)
        {
            _hasCustomRunStatus = true;
            RunStatus = Localization.Chat.OpenWorkspaceFirst;
            return;
        }

        var generation = _chatGeneration;
        _hasCustomRunStatus = true;
        RunStatus = Localization.Common.Running;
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
            RunStatus = Localization.Chat.TurnSummary(result.Status.ToString(),
                result.ToolCalls.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
        }
        catch (OperationCanceledException)
        {
            if (generation != _chatGeneration)
            {
                return;
            }

            RunStatus = cancellationToken.IsCancellationRequested ? Localization.Common.Canceled : Localization.Common.TimedOut;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            if (generation != _chatGeneration)
            {
                return;
            }

            Output = exception.Message;
            RunStatus = Localization.Common.Failed;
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
            IssueStatus = Localization.Chat.OpenWorkspaceFirst;
            return;
        }

        var generation = _chatGeneration;
        IssueStatus = Localization.Chat.PlanningIssue;
        try
        {
            var repository = new RepositoryReference(Platform, new Uri(ApiAddress, UriKind.Absolute), Project, CredentialVariable);
            var directory = Browser.ResolveActiveDirectory();
            var result = await _issues.CreateAsync(repository, directory, Prompt, cancellationToken).ConfigureAwait(true);
            if (generation != _chatGeneration)
            {
                return;
            }

            var issueNumber = result.Issue.Number.ToString(System.Globalization.CultureInfo.CurrentCulture);
            IssueStatus = result.Created
                ? Localization.Chat.IssueCreated(issueNumber, result.Issue.Title)
                : Localization.Chat.IssueReused(issueNumber, result.Issue.Title);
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