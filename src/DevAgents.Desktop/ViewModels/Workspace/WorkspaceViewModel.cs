// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Desktop.ViewModels;

[Transient]
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Activated by generated dependency injection registration.")]
internal sealed partial class WorkspaceViewModel : ObservableObject, IDisposable
{
    private const double MINIMUM_CONTENT_WIDTH = 360;

    private readonly IChatService _chat;

    private readonly IRuntimeService _runtime;

    private readonly IEngineeringToolsService _engineeringTools;

    private readonly IAppearanceService _appearance;

    private readonly BackgroundOperationScope _backgroundScope = new();

    private readonly ITaskService? _tasks;

    private readonly IDesktopPreferenceService? _desktopPreferences;

    private readonly IApplicationUpdateService? _updates;

    private readonly IAgentActivityService? _activity;

    private readonly IChatModeRegistry? _chatModes;

    private readonly IDiagnosticsService? _diagnostics;

    private readonly ILogger<WorkspaceViewModel>? _logger;

    private readonly WorkspaceServiceOptions _workspaceOptions;

    private readonly AgentRuntimeOptions _runtimeOptions;

    private bool _hasProjectBreadcrumb;

    private bool _breadcrumbRefreshQueued;

    private bool _applyingAppearance;

    private bool _hasCustomRunStatus;

    private bool _stopping;

    private double _workspaceSurfaceWidth;

    private Task? _appearanceSave;

    public WorkspaceViewModel(IChatService chat,
        IRuntimeService runtime, IEngineeringToolsService engineeringTools, IWorkspaceService workspace,
        IAppearanceService appearance, ITaskService? tasks = null, IManagedIssueService? managedIssues = null,
        IProjectObjectResolver? resolver = null, IApplicationUpdateService? updates = null,
        IOptions<WorkspaceServiceOptions>? workspaceOptions = null,
        IOptions<AgentRuntimeOptions>? runtimeOptions = null,
        IDesktopPreferenceService? desktopPreferences = null,
        IAgentActivityService? activity = null,
        IChatModeRegistry? chatModes = null,
        IDiagnosticsService? diagnostics = null,
        ILogger<WorkspaceViewModel>? logger = null)
    {
        _chat = chat;
        _runtime = runtime;
        _engineeringTools = engineeringTools;
        _appearance = appearance;
        _tasks = tasks;
        _desktopPreferences = desktopPreferences;
        _updates = updates;
        _activity = activity;
        _chatModes = chatModes;
        _diagnostics = diagnostics;
        _logger = logger;
        _workspaceOptions = workspaceOptions?.Value ?? new();
        _runtimeOptions = runtimeOptions?.Value ?? new();
        TedToolkit.Localizations.LocalizationSettings.Culture = appearance.State.ResolvedCulture;
        Browser = new(workspace, tasks: tasks, managedIssues: managedIssues, resolver: resolver,
            workspaceOptions: _workspaceOptions, runtime: runtime);
        Browser.ContextChanging += (_, _) =>
        {
            ClearSecondaryViews();
            ResetChatScope();
        };
        Browser.NavigationActivated += (_, _) => ClearSecondaryViews();
        Browser.TaskFieldSuggestionRequested += RequestTaskFieldSuggestionInChatAsync;
        Browser.PropertyChanged += (_, args) =>
        {
            var projectPresenceChanged = _hasProjectBreadcrumb != Browser.HasProject;
            _hasProjectBreadcrumb = Browser.HasProject;
            if (projectPresenceChanged || args.PropertyName is nameof(Browser.SelectedGroup) or nameof(Browser.SelectedEntry)
                or nameof(Browser.Groups) or nameof(Browser.Title) or nameof(Browser.IsOpen) or nameof(Browser.IsAtRoot)
                or nameof(Browser.IsIssueDetailOpen) or nameof(Browser.IssueDetailReference) or nameof(Browser.IssueDetailNativeReference)
                or nameof(Browser.SelectedProjectTab) or nameof(Browser.IsTaskDetailOpen)
                or nameof(Browser.TaskDetailTab) or nameof(Browser.TaskDetailReference))
            {
                QueueBreadcrumbRefresh();
            }

            if (args.PropertyName is nameof(Browser.HasActivePreparations)
                or nameof(Browser.ShowPreparingStatusIndicator)
                or nameof(Browser.PreparationQueueSummaryText))
            {
                OnPropertyChanged(nameof(HasActivePreparations));
                OnPropertyChanged(nameof(ShowPreparingStatusIndicator));
                OnPropertyChanged(nameof(PreparationQueueSummaryText));
            }

            if (args.PropertyName is nameof(Browser.PreparationQueue)
                or nameof(Browser.IsValidatingTask)
                or nameof(Browser.IsSuggestingFieldFix))
            {
                RefreshActiveAgentWork();
            }

            if (args.PropertyName is nameof(Browser.RootDirectory) or nameof(Browser.IsOpen))
            {
                RefreshActiveAgentWork();
                _backgroundScope.Run(RefreshActiveChatSessionsAsync);
            }

            if (args.PropertyName == nameof(Browser.IsViewingWorkspace))
            {
                OnPropertyChanged(nameof(ShowWorkspaceChat));
            }

            OnBrowserChatScopeChanged(args.PropertyName);
        };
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
        ApplicationChatAgentRole = new(AgentRole.Chat, SaveApplicationAgentRoles);
        ApplicationPrepareAgentRole = new(AgentRole.Prepare, SaveApplicationAgentRoles);
        ApplicationValidationAgentRole = new(AgentRole.Validation, SaveApplicationAgentRoles);
        ApplicationDeveloperAgentRole = new(AgentRole.Developer, SaveApplicationAgentRoles);
        ApplicationReviewerAgentRole = new(AgentRole.Reviewer, SaveApplicationAgentRoles);
        _backgroundScope.Run(_ => RefreshApplicationAgentRolesAsync());
        ActivityFeed = new(
            _activity,
            Browser,
            () => PendingDecisions,
            MarkChatScopeUnread,
            ClearSecondaryViews,
            value => ShowChat = value,
            value => ShowPendingDecisions = value);
        ActivityFeed.PropertyChanged += OnActivityFeedPropertyChanged;
        PropertyChanged += OnWorkspaceActivityDependencyChanged;
        InitializeActivityFeed();
    }

    public AgentActivityFeedViewModel ActivityFeed { get; }

    private void OnActivityFeedPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            return;
        }

        OnPropertyChanged(args.PropertyName);
    }

    private void OnWorkspaceActivityDependencyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(PendingDecisions))
        {
            return;
        }

        _backgroundScope.Run(_ => ActivityFeed.ReconcilePendingDecisionsAsync());
    }

    public bool HasActivePreparations
    {
        get
        {
            return Browser.HasActivePreparations;
        }
    }

    public bool ShowPreparingStatusIndicator
    {
        get
        {
            return Browser.ShowPreparingStatusIndicator;
        }
    }

    public string PreparationQueueSummaryText
    {
        get
        {
            return Browser.PreparationQueueSummaryText;
        }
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
    public partial IReadOnlyList<AppearancePaletteOption> PaletteOptions { get; set; } = [];

    [ObservableProperty]
    public partial AppearancePalette SelectedPalette { get; set; } = AppearancePalette.Slate;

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
    public partial bool ShowReviews { get; set; }

    public bool ShowTasks
    {
        get
        {
            return !ShowReviews;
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
        if (value)
        {
            MarkChatKeyRead(CurrentConversationKey);
            QueueChatRefresh();
        }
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
        ShowReviews = false;
    }

    [RelayCommand]
    private void OpenReviews()
    {
        ShowReviews = true;
    }

    partial void OnSelectedLanguageChanged(LocalizedOption<AppearanceLanguage>? value)
    {
        if (!_applyingAppearance && value is not null)
        {
            _appearanceSave = SaveAppearancePreferenceAsync(
                value.Value,
                SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
                SelectedPalette);
        }
    }

    partial void OnSelectedThemeChanged(LocalizedOption<AppearanceTheme>? value)
    {
        if (!_applyingAppearance && value is not null)
        {
            _appearanceSave = SaveAppearancePreferenceAsync(
                SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
                value.Value,
                SelectedPalette);
        }
    }

    [RelayCommand]
    private void SelectPalette(AppearancePalette palette)
    {
        if (_applyingAppearance || palette == SelectedPalette)
        {
            return;
        }

        _appearanceSave = SaveAppearancePreferenceAsync(
            SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
            SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
            palette);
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
        PropertyChanged -= OnWorkspaceActivityDependencyChanged;
        ActivityFeed.PropertyChanged -= OnActivityFeedPropertyChanged;
        ActivityFeed.Dispose();
        var commands = new IAsyncRelayCommand[]
        {
            CheckConnectionCommand,
            CheckForUpdatesCommand, DownloadUpdateCommand, RestartToUpdateCommand, ActivateUpdateIndicatorCommand,
            RefreshAiProfileCommand, AddAiProfileCommand, ReconnectAiProfileCommand,
            SendChatCommand, ApproveDecisionCommand, RejectDecisionCommand,
            RetryDecisionCommand, RefreshChatCommand,
            OpenPendingDecisionCommand, Browser.OpenObjectReferenceCommand,
            Browser.DiscoverCommand, Browser.RefreshCommand, Browser.ConfigureRemoteCommand, Browser.LinkRepositoryCommand,
            Browser.ConnectCommand, Browser.ReconnectCommand, Browser.RenameConnectionCommand, Browser.RemoveConnectionCommand,
            Browser.ChooseProjectConnectionCommand, Browser.InheritScopeConnectionCommand,
            Browser.RelinkCommand, Browser.RemoveCommand, Browser.PrepareOnlyCommand, Browser.PrepareAndQueueCommand,
            Browser.RetryPreparationCommand, Browser.ApplyPrimaryTaskActionCommand,
            Browser.CancelTaskCommand, Browser.SaveTaskDefinitionCommand,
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
            _ = await Browser.FlushIssueAnnotationsAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // All command tasks are settled by WhenAll.
        }
        finally
        {
            Dispose();
        }
    }

    public void Dispose()
    {
        _backgroundScope.Dispose();
        Browser.Dispose();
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

            var isDark = state.Preference.Theme == AppearanceTheme.Dark
                || (state.Preference.Theme == AppearanceTheme.System
                    && Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
            PaletteOptions = BuildPaletteOptions(state.Preference.Palette, isDark);
            SelectedPalette = state.Preference.Palette;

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

        ApplyState(_runtime.State);
        RefreshEngineeringTools();
        Browser.RefreshLocalization();
        RefreshChatLocalization();
        RefreshUpdateLocalization();
        RefreshDesktopPreferenceLocalization();
        RefreshActivityLocalization();
        RefreshSessionsLocalization();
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

    private static AppearancePaletteOption[] BuildPaletteOptions(AppearancePalette selected, bool isDark)
    {
        return new AppearancePaletteOption[]
        {
            CreateOption(AppearancePalette.Slate, Localization.Appearance.PaletteSlate),
            CreateOption(AppearancePalette.Neutral, Localization.Appearance.PaletteNeutral),
            CreateOption(AppearancePalette.Catppuccin, Localization.Appearance.PaletteCatppuccin),
            CreateOption(AppearancePalette.Nord, Localization.Appearance.PaletteNord),
            CreateOption(AppearancePalette.WarmPaper, Localization.Appearance.PaletteWarmPaper),
            CreateOption(AppearancePalette.TokyoNight, Localization.Appearance.PaletteTokyoNight),
        };

        AppearancePaletteOption CreateOption(AppearancePalette palette, string label)
        {
            var preview = DesktopThemePalettes.GetPreview(palette, isDark);
            return new(
                palette,
                label,
                palette == selected,
                preview.Canvas,
                preview.Panel,
                preview.Primary,
                preview.WorkspaceIcon,
                preview.ExecutionIcon,
                preview.AiIcon,
                preview.GitIcon);
        }
    }

    private async Task SaveAppearancePreferenceAsync(
        AppearanceLanguage language,
        AppearanceTheme theme,
        AppearancePalette palette)
    {
        IsAppearanceBusy = true;
        try
        {
            var state = await _appearance.SetPreferenceAsync(
                    new AppearancePreference(language, theme, palette),
                    CancellationToken.None)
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
}