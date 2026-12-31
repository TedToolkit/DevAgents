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

    private readonly IWorkspaceService _workspace;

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
        IRuntimeService runtime, IWorkspaceService workspace,
        IAppearanceService appearance, ITaskService? tasks = null, IManagedIssueService? managedIssues = null,
        IProjectObjectResolver? resolver = null, IApplicationUpdateService? updates = null,
        IOptions<WorkspaceServiceOptions>? workspaceOptions = null,
        IOptions<AgentRuntimeOptions>? runtimeOptions = null,
        IDesktopPreferenceService? desktopPreferences = null,
        IAgentActivityService? activity = null,
        IChatModeRegistry? chatModes = null,
        IDiagnosticsService? diagnostics = null,
        ILogger<WorkspaceViewModel>? logger = null,
        IReviewWorkflowService? reviewWorkflow = null,
        INotificationService? notifications = null,
        IChatDictationService? dictation = null,
        IBulkActionService? bulkActions = null)
    {
        _chat = chat;
        _dictation = dictation;
        _runtime = runtime;
        _workspace = workspace;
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
        Notifications = new(notifications);
        Browser = new(workspace, tasks: tasks, managedIssues: managedIssues, resolver: resolver,
            workspaceOptions: _workspaceOptions, runtime: runtime, reviewWorkflow: reviewWorkflow,
            notifications: notifications, bulkActions: bulkActions);
        Browser.ContextChanging += (_, _) =>
        {
            ClearSecondaryViews();
            ResetChatScope();
        };
        Browser.NavigationActivated += (_, _) => ClearSecondaryViews();
        Browser.TaskFieldSuggestionRequested += RequestTaskFieldSuggestionInChatAsync;
        Browser.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Browser.Connections))
            {
                foreach (var planner in _chatStore.ProjectPlanners.Values)
                {
                    planner.UpdateAccounts(Browser.Connections);
                }
            }

            var projectPresenceChanged = _hasProjectBreadcrumb != Browser.HasProject;
            _hasProjectBreadcrumb = Browser.HasProject;
            if (projectPresenceChanged || args.PropertyName is nameof(Browser.SelectedGroup) or nameof(Browser.SelectedEntry)
                or nameof(Browser.Groups) or nameof(Browser.Title) or nameof(Browser.IsOpen) or nameof(Browser.IsAtRoot)
                or nameof(Browser.IsIssueDetailOpen) or nameof(Browser.IssueDetailReference) or nameof(Browser.IssueDetailNativeReference)
                or nameof(Browser.IsReviewDetailOpen) or nameof(Browser.ReviewDetailReference)
                or nameof(Browser.ReviewDetailNativeReference)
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
                or nameof(Browser.ValidationWork)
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

    internal Task PendingAppearanceSave
    {
        get
        {
            return _appearanceSave ?? Task.CompletedTask;
        }
    }

    public WorkspaceBrowserViewModel Browser { get; }

    public NotificationSettingsViewModel Notifications { get; }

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
    [NotifyPropertyChangedFor(nameof(IsCustomPaletteSelected))]
    public partial AppearancePalette SelectedPalette { get; set; } = AppearancePalette.Slate;

    public bool IsCustomPaletteSelected
    {
        get
        {
            return SelectedPalette == AppearancePalette.Custom;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<AppearancePalette>> CustomBasePaletteOptions { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<AppearancePalette>? SelectedCustomBasePalette { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingCustomLight))]
    public partial bool IsEditingCustomDark { get; set; }

    public bool IsEditingCustomLight
    {
        get
        {
            return !IsEditingCustomDark;
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<CustomThemeColorGroup> CustomColorGroups { get; set; } = [];

    private CustomThemePalette? _customTheme;

    private AppearanceSettingsState? _lastAppliedAppearanceState;

    private string? _lastOptionsCulture;

    private AppearancePaletteOption[]? _paletteOptionsCache;

    private bool? _lastPalettePreviewIsDark;

    private string? _lastPalettePreviewCulture;

    private CustomThemePalette? _lastPalettePreviewCustomTheme;

    private int _appearanceSaveVersion;

    private AppearancePreference? _pendingPreference;

    private CustomThemeColorGroup[]? _customColorGroupsCache;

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
        if (!value)
        {
            CancelDictation();
        }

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
                SelectedPalette,
                _customTheme);
        }
    }

    partial void OnSelectedThemeChanged(LocalizedOption<AppearanceTheme>? value)
    {
        if (!_applyingAppearance && value is not null)
        {
            _appearanceSave = SaveAppearancePreferenceAsync(
                SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
                value.Value,
                SelectedPalette,
                _customTheme);
        }
    }

    partial void OnSelectedCustomBasePaletteChanged(LocalizedOption<AppearancePalette>? value)
    {
        if (_applyingAppearance || value is null || value.Value == AppearancePalette.Custom)
        {
            return;
        }

        var current = _customTheme ?? new CustomThemePalette();
        _customTheme = current with { BasePalette = value.Value, };
        if (Avalonia.Application.Current is { } app)
        {
            DesktopThemePalettes.Apply(app, AppearancePalette.Custom, _customTheme);
        }

        UpdateCustomPreviewCard();
        SyncCustomColorGroupsInPlace();
        _appearanceSave = SaveAppearancePreferenceAsync(
            SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
            SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
            AppearancePalette.Custom,
            _customTheme,
            markBusy: false);
    }

    [RelayCommand]
    private void SelectPalette(AppearancePalette palette)
    {
        if (_applyingAppearance || palette == SelectedPalette)
        {
            return;
        }

        if (palette == AppearancePalette.Custom)
        {
            _customTheme ??= new(
                SelectedPalette != AppearancePalette.Custom ? SelectedPalette : AppearancePalette.Slate);
            IsEditingCustomDark = ResolveIsDark(SelectedTheme?.Value ?? _appearance.State.Preference.Theme);
        }

        var language = SelectedLanguage?.Value ?? _appearance.State.Preference.Language;
        var theme = SelectedTheme?.Value ?? _appearance.State.Preference.Theme;
        if (Avalonia.Application.Current is { } app)
        {
            DesktopThemePalettes.Apply(app, palette, _customTheme);
        }

        _applyingAppearance = true;
        try
        {
            SelectedPalette = palette;
            UpdatePaletteOptionsInPlace(palette, ResolveIsDark(theme), _customTheme);
            if (palette == AppearancePalette.Custom)
            {
                var basePalette = ResolveCustomBasePalette();
                SelectedCustomBasePalette = CustomBasePaletteOptions.FirstOrDefault(item => item.Value == basePalette);
                SyncCustomColorGroupsInPlace();
            }
        }
        finally
        {
            _applyingAppearance = false;
        }

        _appearanceSave = SaveAppearancePreferenceAsync(
            language,
            theme,
            palette,
            _customTheme,
            markBusy: false);
    }

    [RelayCommand]
    private void SetCustomEditingVariant(bool isDark)
    {
        if (IsEditingCustomDark == isDark)
        {
            return;
        }

        IsEditingCustomDark = isDark;
        SyncCustomColorGroupsInPlace();
    }

    [RelayCommand]
    private void ResetCustomTheme()
    {
        var current = _customTheme ?? new();
        _customTheme = IsEditingCustomDark
            ? current with { Dark = null, }
            : current with { Light = null, };
        if (Avalonia.Application.Current is { } app)
        {
            DesktopThemePalettes.Apply(app, AppearancePalette.Custom, _customTheme);
        }

        UpdateCustomPreviewCard();
        SyncCustomColorGroupsInPlace();
        _appearanceSave = SaveAppearancePreferenceAsync(
            SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
            SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
            AppearancePalette.Custom,
            _customTheme,
            markBusy: false);
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _runtime.Changed += RuntimeChanged;
        _appearance.Changed += AppearanceChanged;
        if (_desktopPreferences is not null)
        {
            _desktopPreferences.Changed += DesktopPreferenceChanged;
        }

        Notifications.StartMonitoring();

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
        Notifications.Dispose();
        CancelDictation();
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
        CancelDictation();
        foreach (var attachment in _chatImages.Values.SelectMany(items => items))
        {
            attachment.Preview.Dispose();
        }

        _chatImages.Clear();
        Notifications.Dispose();

        _backgroundScope.Dispose();
        Browser.Dispose();
    }

    private void AppearanceChanged(object? sender, AppearanceStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_pendingPreference is { } pending && !Equals(args.State.Preference, pending))
            {
                return;
            }

            ApplyAppearanceState(args.State);
        });
    }

    private void ApplyAppearanceState(AppearanceSettingsState state)
    {
        if (Equals(_lastAppliedAppearanceState, state))
        {
            return;
        }

        _lastAppliedAppearanceState = state;
        var previousCulture = TedToolkit.Localizations.LocalizationSettings.Culture;
        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, state);
        _applyingAppearance = true;
        try
        {
            if (LanguageOptions.Count == 0
                || !string.Equals(_lastOptionsCulture, state.ResolvedCulture, StringComparison.Ordinal))
            {
                _lastOptionsCulture = state.ResolvedCulture;
                LanguageOptions = new LocalizedOption<AppearanceLanguage>[]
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
                ThemeOptions = new LocalizedOption<AppearanceTheme>[]
                {
                    new(AppearanceTheme.System, Localization.Appearance.ThemeSystem),
                    new(AppearanceTheme.Light, Localization.Appearance.ThemeLight),
                    new(AppearanceTheme.Dark, Localization.Appearance.ThemeDark),
                };
                CustomBasePaletteOptions = new LocalizedOption<AppearancePalette>[]
                {
                    new(AppearancePalette.Slate, Localization.Appearance.PaletteSlate),
                    new(AppearancePalette.Neutral, Localization.Appearance.PaletteNeutral),
                    new(AppearancePalette.Catppuccin, Localization.Appearance.PaletteCatppuccin),
                    new(AppearancePalette.Nord, Localization.Appearance.PaletteNord),
                    new(AppearancePalette.WarmPaper, Localization.Appearance.PaletteWarmPaper),
                    new(AppearancePalette.TokyoNight, Localization.Appearance.PaletteTokyoNight),
                };
            }

            ApplyFontSelections(state.Preference);
            SelectedLanguage = LanguageOptions.FirstOrDefault(item => item.Value == state.Preference.Language);
            SelectedTheme = ThemeOptions.FirstOrDefault(item => item.Value == state.Preference.Theme);

            _customTheme = state.Preference.CustomTheme;
            var isDark = ResolveIsDark(state.Preference.Theme);
            UpdatePaletteOptionsInPlace(state.Preference.Palette, isDark, _customTheme);
            SelectedPalette = state.Preference.Palette;

            var basePalette = ResolveCustomBasePalette();
            SelectedCustomBasePalette = CustomBasePaletteOptions.FirstOrDefault(item => item.Value == basePalette);

            if (state.Preference.Palette == AppearancePalette.Custom)
            {
                SyncCustomColorGroupsInPlace();
            }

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
        Browser.RefreshLocalization();
        RefreshChatLocalization();
        RefreshUpdateLocalization();
        RefreshDesktopPreferenceLocalization();
        Notifications.RefreshLocalization();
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

    public string ExportCustomThemeJson()
    {
        return DesktopThemePalettes.ExportCustomThemeJson(SelectedPalette, _customTheme);
    }

    public async Task<bool> ImportCustomThemeJsonAsync(string json)
    {
        if (!DesktopThemePalettes.TryImportCustomThemeJson(json, out var imported, out var error) || imported is null)
        {
            AppearanceStatus = Localization.Appearance.CustomImportInvalid.Replace(
                "{0}",
                error ?? "Invalid JSON",
                StringComparison.Ordinal);
            return false;
        }

        _customTheme = imported;
        await SaveAppearancePreferenceAsync(
                SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
                SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
                AppearancePalette.Custom,
                _customTheme)
            .ConfigureAwait(true);
        AppearanceStatus = Localization.Appearance.CustomImportSuccess;
        return true;
    }

    public void ReportCustomThemeExported()
    {
        AppearanceStatus = Localization.Appearance.CustomExportSuccess;
    }

    private static bool ResolveIsDark(AppearanceTheme theme)
    {
        return theme == AppearanceTheme.Dark
            || (theme == AppearanceTheme.System
                && Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
    }

    private void UpdatePaletteOptionsInPlace(
        AppearancePalette selected,
        bool isDark,
        CustomThemePalette? customTheme)
    {
        if (_paletteOptionsCache is not null
            && _lastPalettePreviewIsDark == isDark
            && string.Equals(_lastPalettePreviewCulture, _lastOptionsCulture, StringComparison.Ordinal))
        {
            foreach (var option in _paletteOptionsCache)
            {
                option.SetSelection(option.Value == selected);
            }

            if (!Equals(_lastPalettePreviewCustomTheme, customTheme))
            {
                _paletteOptionsCache[^1].UpdatePreview(
                    DesktopThemePalettes.GetPreview(AppearancePalette.Custom, isDark, customTheme));
                _lastPalettePreviewCustomTheme = customTheme;
            }

            return;
        }

        (AppearancePalette Palette, string Label)[] entries =
        [
            (AppearancePalette.Slate, Localization.Appearance.PaletteSlate),
            (AppearancePalette.Neutral, Localization.Appearance.PaletteNeutral),
            (AppearancePalette.Catppuccin, Localization.Appearance.PaletteCatppuccin),
            (AppearancePalette.Nord, Localization.Appearance.PaletteNord),
            (AppearancePalette.WarmPaper, Localization.Appearance.PaletteWarmPaper),
            (AppearancePalette.TokyoNight, Localization.Appearance.PaletteTokyoNight),
            (AppearancePalette.Custom, Localization.Appearance.PaletteCustom),
        ];

        if (_paletteOptionsCache is null)
        {
            var created = new AppearancePaletteOption[entries.Length];
            for (var i = 0; i < entries.Length; i++)
            {
                var (palette, label) = entries[i];
                var preview = DesktopThemePalettes.GetPreview(palette, isDark, customTheme);
                created[i] = new(palette, label, palette == selected, preview);
            }

            _paletteOptionsCache = created;
            PaletteOptions = created;
        }
        else
        {
            for (var i = 0; i < entries.Length; i++)
            {
                var (palette, label) = entries[i];
                var preview = DesktopThemePalettes.GetPreview(palette, isDark, customTheme);
                _paletteOptionsCache[i].Update(label, palette == selected, preview);
            }
        }

        _lastPalettePreviewIsDark = isDark;
        _lastPalettePreviewCulture = _lastOptionsCulture;
        _lastPalettePreviewCustomTheme = customTheme;
    }

    private AppearancePalette ResolveCustomBasePalette()
    {
        return _customTheme?.BasePalette is { } configured && configured != AppearancePalette.Custom
            ? configured
            : AppearancePalette.Slate;
    }

    private void UpdateCustomPreviewCard()
    {
        if (_paletteOptionsCache is not { Length: > 0, })
        {
            return;
        }

        var isDark = ResolveIsDark(SelectedTheme?.Value ?? _appearance.State.Preference.Theme);
        _paletteOptionsCache[^1].UpdatePreview(
            DesktopThemePalettes.GetPreview(AppearancePalette.Custom, isDark, _customTheme));
        _lastPalettePreviewCustomTheme = _customTheme;
    }

    private void SyncCustomColorGroupsInPlace()
    {
        var basePalette = ResolveCustomBasePalette();
        var isDark = IsEditingCustomDark;
        (string Title, (string Key, string Label)[] Entries)[] schema =
        [
            (Localization.Appearance.CustomGroupSurfaces,
                [
                    ("SurfaceCanvasBrush", Localization.Appearance.ColorCanvas),
                    ("SurfacePanelBrush", Localization.Appearance.ColorPanel),
                    ("SurfaceRaisedBrush", Localization.Appearance.ColorRaised),
                    ("BorderOutlineBrush", Localization.Appearance.ColorBorder),
                    ("TextPrimaryBrush", Localization.Appearance.ColorText),
                ]),
            (Localization.Appearance.CustomGroupAccents,
                [
                    ("ActionPrimaryBrush", Localization.Appearance.ColorPrimary),
                    ("LinkBrush", Localization.Appearance.ColorLink),
                    ("StatusInfoBrush", Localization.Appearance.ColorStatusInfo),
                    ("StatusSuccessBrush", Localization.Appearance.ColorStatusSuccess),
                    ("StatusWarningBrush", Localization.Appearance.ColorStatusWarning),
                    ("StatusDangerBrush", Localization.Appearance.ColorStatusDanger),
                ]),
            (Localization.Appearance.CustomGroupIcons,
                [
                    ("IconCategoryWorkspaceBrush", Localization.Appearance.ColorIconWorkspace),
                    ("IconCategoryCodeBrush", Localization.Appearance.ColorIconCode),
                    ("IconCategoryExecutionBrush", Localization.Appearance.ColorIconExecution),
                    ("IconCategoryAiBrush", Localization.Appearance.ColorIconAi),
                    ("IconCategoryGitBrush", Localization.Appearance.ColorIconGit),
                    ("IconCategoryDangerBrush", Localization.Appearance.ColorIconDanger),
                ]),
            (Localization.Appearance.CustomGroupBrands,
                [
                    ("BrandCodexBrush", Localization.Agents.Codex),
                    ("BrandClaudeBrush", "Claude"),
                    ("BrandGeminiBrush", Localization.Agents.Gemini),
                    ("BrandAcpBrush", Localization.Agents.Acp),
                ]),
        ];

        if (_customColorGroupsCache is null)
        {
            var groups = new CustomThemeColorGroup[schema.Length];
            for (var g = 0; g < schema.Length; g++)
            {
                var (title, entries) = schema[g];
                var items = new CustomThemeColorItem[entries.Length];
                for (var i = 0; i < entries.Length; i++)
                {
                    var (key, label) = entries[i];
                    var baseColor = DesktopThemePalettes.GetColor(basePalette, isDark, key);
                    var currentColor = DesktopThemePalettes.GetColor(AppearancePalette.Custom, isDark, key, _customTheme);
                    items[i] = new(key, label, in baseColor, in currentColor, ApplyCustomColorOverride);
                }

                groups[g] = new(title, items);
            }

            _customColorGroupsCache = groups;
            CustomColorGroups = groups;
            return;
        }

        for (var g = 0; g < schema.Length; g++)
        {
            var (title, entries) = schema[g];
            var group = _customColorGroupsCache[g];
            group.SetTitle(title);
            for (var i = 0; i < entries.Length; i++)
            {
                var (key, label) = entries[i];
                var baseColor = DesktopThemePalettes.GetColor(basePalette, isDark, key);
                var currentColor = DesktopThemePalettes.GetColor(AppearancePalette.Custom, isDark, key, _customTheme);
                group.Items[i].Sync(label, in baseColor, in currentColor);
            }
        }
    }

    private void ApplyCustomColorOverride(string key, string? hex, bool persist)
    {
        var current = _customTheme ?? new(
            SelectedCustomBasePalette?.Value ?? AppearancePalette.Slate);
        var source = IsEditingCustomDark ? current.Dark : current.Light;
        var updated = source is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(source, StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(hex))
        {
            updated.Remove(key);
        }
        else
        {
            updated[key] = hex;
        }

        var normalized = updated.Count == 0 ? null : updated;
        _customTheme = IsEditingCustomDark
            ? current with { Dark = normalized, }
            : current with { Light = normalized, };

        if (Avalonia.Application.Current is { } app)
        {
            if (persist)
            {
                DesktopThemePalettes.Apply(app, AppearancePalette.Custom, _customTheme);
            }
            else
            {
                var effectiveColor = hex is not null && CustomThemePalette.IsValidHexColor(hex)
                    ? Avalonia.Media.Color.Parse(hex)
                    : DesktopThemePalettes.GetColor(ResolveCustomBasePalette(), IsEditingCustomDark, key);
                var effectiveHex = hex ?? DesktopThemePalettes.FormatHex(in effectiveColor);
                DesktopThemePalettes.ApplySingleToken(app, IsEditingCustomDark, key, effectiveHex);
            }
        }

        UpdateCustomPreviewCard();

        if (!persist)
        {
            return;
        }

        _appearanceSave = SaveAppearancePreferenceAsync(
            SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
            SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
            AppearancePalette.Custom,
            _customTheme,
            markBusy: false);
    }

    private async Task SaveAppearancePreferenceAsync(
        AppearanceLanguage language,
        AppearanceTheme theme,
        AppearancePalette palette,
        CustomThemePalette? customTheme,
        bool markBusy = true)
    {
        if (markBusy)
        {
            IsAppearanceBusy = true;
        }

        var saveVersion = ++_appearanceSaveVersion;
        var previous = _appearanceSave;
        var preference = new AppearancePreference(language, theme, palette, customTheme,
            SelectedTextFont == App.TextFont.Name ? null : SelectedTextFont,
            SelectedCodeFont == App.CodeFont.Name ? null : SelectedCodeFont);
        _pendingPreference = preference;
        try
        {
            if (previous is not null)
            {
                try
                {
                    await previous.ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    // Previous save was cancelled.
                }
            }

            if (saveVersion != _appearanceSaveVersion)
            {
                return;
            }

            var state = await Task.Run(
                    () => _appearance.SetPreferenceAsync(preference, CancellationToken.None))
                .ConfigureAwait(true);
            if (saveVersion != _appearanceSaveVersion)
            {
                return;
            }

            _pendingPreference = null;
            ApplyAppearanceState(state);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            if (saveVersion == _appearanceSaveVersion)
            {
                _pendingPreference = null;
                AppearanceStatus = exception.Message;
            }
        }
        finally
        {
            if (markBusy && saveVersion == _appearanceSaveVersion)
            {
                IsAppearanceBusy = false;
            }
        }
    }
}