// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Desktop.ViewModels;

[Transient]
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Activated by generated dependency injection registration.")]
internal sealed partial class WorkspaceViewModel : ObservableObject
{
    private const double MINIMUM_CONTENT_WIDTH = 360;

    private readonly IRepositoryService _repositories;

    private readonly IChatService _chat;

    private readonly IRuntimeService _runtime;

    private readonly IEngineeringToolsService _engineeringTools;

    private readonly IAppearanceService _appearance;

    private readonly IDesktopPreferenceService? _desktopPreferences;

    private readonly IApplicationUpdateService? _updates;

    private readonly WorkspaceServiceOptions _workspaceOptions;

    private readonly AgentRuntimeOptions _runtimeOptions;

    private bool _hasProjectBreadcrumb;

    private bool _breadcrumbRefreshQueued;

    private bool _applyingAppearance;

    private bool _hasCustomRunStatus;

    private bool _hasInspectedRepository;

    private bool _stopping;

    private double _workspaceSurfaceWidth;

    private Task? _appearanceSave;

    public WorkspaceViewModel(IRepositoryService repositories, IChatService chat,
        IRuntimeService runtime, IEngineeringToolsService engineeringTools, IWorkspaceService workspace,
        IAppearanceService appearance, ITaskService? tasks = null, IManagedIssueService? managedIssues = null,
        IProjectObjectResolver? resolver = null, IApplicationUpdateService? updates = null,
        IOptions<WorkspaceServiceOptions>? workspaceOptions = null,
        IOptions<AgentRuntimeOptions>? runtimeOptions = null,
        IDesktopPreferenceService? desktopPreferences = null)
    {
        _repositories = repositories;
        _chat = chat;
        _runtime = runtime;
        _engineeringTools = engineeringTools;
        _appearance = appearance;
        _desktopPreferences = desktopPreferences;
        _updates = updates;
        _workspaceOptions = workspaceOptions?.Value ?? new();
        _runtimeOptions = runtimeOptions?.Value ?? new();
        TedToolkit.Localizations.LocalizationSettings.Culture = appearance.State.ResolvedCulture;
        Browser = new(workspace, tasks: tasks, managedIssues: managedIssues, resolver: resolver,
            workspaceOptions: _workspaceOptions);
        Browser.ContextChanging += (_, _) =>
        {
            ClearSecondaryViews();
            ResetChatScope();
        };
        Browser.NavigationActivated += (_, _) => ClearSecondaryViews();
        Browser.PropertyChanged += (_, args) =>
        {
            var projectPresenceChanged = _hasProjectBreadcrumb != Browser.HasProject;
            _hasProjectBreadcrumb = Browser.HasProject;
            if (projectPresenceChanged || args.PropertyName is nameof(Browser.SelectedGroup) or nameof(Browser.SelectedEntry)
                or nameof(Browser.Groups) or nameof(Browser.Title) or nameof(Browser.IsOpen) or nameof(Browser.IsAtRoot)
                or nameof(Browser.IsIssueDetailOpen) or nameof(Browser.IssueDetailReference) or nameof(Browser.IssueDetailNativeReference)
                or nameof(Browser.SelectedProjectTab) or nameof(Browser.IssueDetailTab))
            {
                QueueBreadcrumbRefresh();
            }

            if (args.PropertyName == nameof(Browser.IsViewingWorkspace))
            {
                OnPropertyChanged(nameof(ShowWorkspaceChat));
            }

            OnBrowserChatScopeChanged(args.PropertyName);
        };
        ApiAddress = repositories.DefaultApiAddress(Platform);
        ApplyAppearanceState(appearance.State);
        if (_desktopPreferences is not null)
        {
            ApplyDesktopPreferenceState(_desktopPreferences.State);
        }
        else
        {
            RefreshShortcutPresentation();
        }

        ApplyState(runtime.State);
        if (_updates is not null)
        {
            ApplyUpdateState(_updates.State);
        }
        else
        {
            RefreshUpdateLocalization();
        }

        RefreshEngineeringTools();
        RefreshChatScopeTitle();
        SelectChatScope(null);
    }

    public WorkspaceBrowserViewModel Browser { get; }

    private void QueueBreadcrumbRefresh()
    {
        if (_breadcrumbRefreshQueued)
        {
            return;
        }

        _breadcrumbRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _breadcrumbRefreshQueued = false;
            OnPropertyChanged(nameof(HeaderBreadcrumbs));
        }, DispatcherPriority.Normal);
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
    public partial string RepositoryStatus { get; set; } = Localization.Repository.NoRepositoryInspected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkspaceTitle))]
    public partial string WorkspaceDirectory { get; set; } = Environment.CurrentDirectory;

    [ObservableProperty]
    public partial string RunStatus { get; set; } = Localization.Common.Idle;

    [ObservableProperty]
    public partial string PassengerStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    public partial string PassengerLocation { get; set; } = "";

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
    public partial bool ShowNavigation { get; set; } = true;

    [ObservableProperty]
    public partial double NavigationPaneLength { get; set; } = 270;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWorkspaceChat))]
    public partial bool ShowChat { get; set; } = true;

    public bool ShowWorkspaceChat
    {
        get
        {
            return ShowChat;
        }
    }

    [ObservableProperty]
    public partial double ChatPaneLength { get; set; } = 390;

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

    public void ResizeNavigation(double delta)
    {
        var limit = PaneWidthLimit(180, 520, ShowChat ? ChatPaneLength : 0);
        NavigationPaneLength = Math.Clamp(NavigationPaneLength + delta, 180, limit);
    }

    public void ResizeChat(double delta)
    {
        var limit = PaneWidthLimit(280, 680, ShowNavigation ? NavigationPaneLength : 0);
        ChatPaneLength = Math.Clamp(ChatPaneLength + delta, 280, limit);
    }

    internal void SetWorkspaceSurfaceWidth(double width)
    {
        if (width <= 0)
        {
            return;
        }

        _workspaceSurfaceWidth = width;
        ConstrainPaneWidths();
    }

    partial void OnShowNavigationChanged(bool value)
    {
        ConstrainPaneWidths();
    }

    partial void OnShowChatChanged(bool value)
    {
        ConstrainPaneWidths();
    }

    private void ConstrainPaneWidths()
    {
        if (ShowNavigation)
        {
            NavigationPaneLength = Math.Min(NavigationPaneLength, PaneWidthLimit(180, 520, ShowChat ? 280 : 0));
        }

        if (!ShowChat)
        {
            return;
        }

        ChatPaneLength = Math.Min(ChatPaneLength, PaneWidthLimit(280, 680, ShowNavigation ? NavigationPaneLength : 0));
    }

    private double PaneWidthLimit(double minimum, double maximum, double otherPaneWidth)
    {
        return _workspaceSurfaceWidth > 0
            ? Math.Clamp(_workspaceSurfaceWidth - MINIMUM_CONTENT_WIDTH - otherPaneWidth, minimum, maximum)
            : maximum;
    }

    public string WorkspaceTitle
    {
        get
        {
            var directory = WorkspaceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.IsNullOrWhiteSpace(directory) ? Localization.Workspace.LocalWorkspace : Path.GetFileName(directory);
        }
    }

    [RelayCommand]
    private void ToggleNavigation()
    {
        ShowNavigation = !ShowNavigation;
    }

    [RelayCommand]
    private void ToggleChat()
    {
        ShowChat = !ShowChat;
    }

    [RelayCommand]
    private void OpenWorkspaceHome()
    {
        ClearSecondaryViews();
        Browser.ManageWorkspaceCommand.Execute(null);
    }

    [RelayCommand]
    private void OpenApplicationHome()
    {
        ClearSecondaryViews();
        Browser.ShowApplicationHomeCommand.Execute(null);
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
        if (_desktopPreferences is not null)
        {
            _desktopPreferences.Changed += DesktopPreferenceChanged;
        }

        if (_updates is not null)
        {
            _updates.Changed += UpdateServiceChanged;
            _updates.RestartShutdownRequested += UpdateRestartRequested;
        }

        try
        {
            var runtimeTask = Task.Run(() => _runtime.MonitorAsync(cancellationToken), cancellationToken);
            if (_updates is null)
            {
                await runtimeTask.ConfigureAwait(false);
            }
            else
            {
                var updateTask = Task.Run(() => _updates.MonitorAsync(cancellationToken), cancellationToken);
                await Task.WhenAll(runtimeTask, updateTask).ConfigureAwait(false);
            }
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
            if (_desktopPreferences is not null)
            {
                _desktopPreferences.Changed -= DesktopPreferenceChanged;
            }

            if (_updates is not null)
            {
                _updates.Changed -= UpdateServiceChanged;
                _updates.RestartShutdownRequested -= UpdateRestartRequested;
            }
        }
    }

    public async Task StopAsync()
    {
        _stopping = true;
        _chatGeneration++;
        var commands = new IAsyncRelayCommand[]
        {
            CheckConnectionCommand,
            CheckForUpdatesCommand, DownloadUpdateCommand, RestartToUpdateCommand, ActivateUpdateIndicatorCommand,
            RefreshAiProfileCommand, AddAiProfileCommand, ReconnectAiProfileCommand,
            InspectRepositoryCommand, SendChatCommand, PrepareIssueCommand, ReviseTaskCommand,
            ClarifyPreparationCommand, AnalyzeIssueFromChatCommand, ApproveDecisionCommand, RejectDecisionCommand,
            RetryDecisionCommand, RefreshChatCommand,
            OpenPendingDecisionCommand, Browser.AnalyzeIssueDefinitionCommand, Browser.OpenObjectReferenceCommand,
            Browser.DiscoverCommand, Browser.RefreshCommand, Browser.ConfigureRemoteCommand, Browser.LinkRepositoryCommand,
            Browser.ConnectCommand, Browser.ReconnectCommand, Browser.RenameConnectionCommand, Browser.RemoveConnectionCommand,
            Browser.ChooseProjectConnectionCommand,
            Browser.RelinkCommand, Browser.RemoveCommand, Browser.PrepareOnlyCommand, Browser.PrepareAndQueueCommand,
            Browser.RetryPreparationCommand, Browser.QueueTaskCommand, Browser.PrepareDetailIssueCommand,
            Browser.PrepareAndQueueDetailIssueCommand,
        };
        foreach (var command in commands)
        {
            command.Cancel();
        }

        var tasks = commands.Select(command => command.ExecutionTask)
            .Append(_preferenceSave)
            .Append(_appearanceSave)
            .Append(_desktopPreferenceSave)
            .Append(_updatePreferenceSave)
            .OfType<Task>();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // All command tasks are settled by WhenAll.
        }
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
        RefreshChatLocalization();
        RefreshUpdateLocalization();
        RefreshDesktopPreferenceLocalization();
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

    [RelayCommand]
    private void RefreshEngineeringTools()
    {
        var passenger = _engineeringTools.InspectPassenger();
        PassengerStatus = passenger.Available ? Localization.Common.Available : Localization.Common.Missing;
        PassengerLocation = passenger.ExecutablePath ?? Localization.EngineeringTools.PassengerMissing;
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
}