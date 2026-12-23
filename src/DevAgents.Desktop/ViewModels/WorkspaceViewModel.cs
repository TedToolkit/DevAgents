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

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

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

    private readonly HashSet<Guid> _checkingProfiles = [];

    private bool _hasProjectBreadcrumb;

    private bool _breadcrumbRefreshQueued;

    private bool _applyingState;

    private bool _applyingAppearance;

    private bool _hasCustomRunStatus;

    private bool _hasInspectedRepository;

    private bool _stopping;

    private double _workspaceSurfaceWidth;

    private Task? _preferenceSave;

    private Task? _appearanceSave;

    public WorkspaceViewModel(IRepositoryService repositories, IChatService chat,
        IRuntimeService runtime, IEngineeringToolsService engineeringTools, IWorkspaceService workspace,
        IAppearanceService appearance, ITaskService? tasks = null, IManagedIssueService? managedIssues = null,
        IProjectObjectResolver? resolver = null)
    {
        _repositories = repositories;
        _chat = chat;
        _runtime = runtime;
        _engineeringTools = engineeringTools;
        _appearance = appearance;
        TedToolkit.Localizations.LocalizationSettings.Culture = appearance.State.ResolvedCulture;
        Browser = new(workspace, tasks: tasks, managedIssues: managedIssues, resolver: resolver);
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
        ApplyState(runtime.State);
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
    public partial string ConnectionStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    public partial string RepositoryStatus { get; set; } = Localization.Repository.NoRepositoryInspected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkspaceTitle))]
    public partial string WorkspaceDirectory { get; set; } = Environment.CurrentDirectory;

    [ObservableProperty]
    public partial string RunStatus { get; set; } = Localization.Common.Idle;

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
    [NotifyPropertyChangedFor(nameof(CanRefreshCodex))]
    [NotifyPropertyChangedFor(nameof(CanRefreshGemini))]
    public partial bool IsRuntimeBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckingRuntime))]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    [NotifyPropertyChangedFor(nameof(CanRefreshCodex))]
    [NotifyPropertyChangedFor(nameof(ShowRuntimeLoadingIndicator))]
    [NotifyPropertyChangedFor(nameof(ShowRuntimeEmptyIndicator))]
    public partial bool IsCheckingCodex { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckingRuntime))]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    [NotifyPropertyChangedFor(nameof(CanRefreshGemini))]
    [NotifyPropertyChangedFor(nameof(ShowRuntimeLoadingIndicator))]
    [NotifyPropertyChangedFor(nameof(ShowRuntimeEmptyIndicator))]
    public partial bool IsCheckingGemini { get; set; } = true;

    public bool IsCheckingRuntime
    {
        get
        {
            return IsCheckingCodex || IsCheckingGemini;
        }
    }

    public bool CanRefreshRuntime
    {
        get
        {
            return !IsRuntimeBusy && !IsCheckingRuntime;
        }
    }

    public bool CanRefreshCodex
    {
        get
        {
            return !IsRuntimeBusy && !IsCheckingCodex;
        }
    }

    public bool CanRefreshGemini
    {
        get
        {
            return !IsRuntimeBusy && !IsCheckingGemini;
        }
    }

    [ObservableProperty]
    public partial bool CanSignIn { get; set; }

    [ObservableProperty]
    public partial bool CanSignInGemini { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<RuntimeKind>> SelectableRuntimes { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<RuntimeKind>? SelectedRuntime { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<Guid>> SelectableAiProfiles { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<Guid>? SelectedAiProfile { get; set; }

    [ObservableProperty]
    public partial string NewAiProfileName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectedRuntimeIndicators))]
    [NotifyPropertyChangedFor(nameof(ShowRuntimeLoadingIndicator))]
    [NotifyPropertyChangedFor(nameof(ShowRuntimeEmptyIndicator))]
    public partial IReadOnlyList<RuntimeStatusItem> RuntimeUsageIndicators { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeStatusGroup> RuntimeUsageIndicatorGroups { get; set; } = [];

    public bool HasConnectedRuntimeIndicators
    {
        get
        {
            return RuntimeUsageIndicators.Count > 0;
        }
    }

    public bool ShowRuntimeLoadingIndicator
    {
        get
        {
            return !HasConnectedRuntimeIndicators && IsCheckingRuntime;
        }
    }

    public bool ShowRuntimeEmptyIndicator
    {
        get
        {
            return !HasConnectedRuntimeIndicators && !IsCheckingRuntime;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsagePopupSections))]
    public partial IReadOnlyList<RuntimeUsagePopupSection> UsagePopupSections { get; set; } = [];

    public bool HasUsagePopupSections
    {
        get
        {
            return UsagePopupSections.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectedAiItems))]
    public partial IReadOnlyList<ConnectedAiItem> ConnectedAiItems { get; set; } = [];

    public bool HasConnectedAiItems
    {
        get
        {
            return ConnectedAiItems.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectCodex))]
    [NotifyPropertyChangedFor(nameof(IsConnectGemini))]
    [NotifyPropertyChangedFor(nameof(IsConnectClaude))]
    public partial RuntimeKind ConnectDialogProvider { get; set; } = RuntimeKind.Codex;

    public bool IsConnectCodex
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.Codex;
        }
    }

    public bool IsConnectGemini
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.Gemini;
        }
    }

    public bool IsConnectClaude
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.ClaudeCode;
        }
    }

    [ObservableProperty]
    public partial string UsageBarTooltip { get; set; } = Localization.Agents.CheckingRuntime;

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
    public partial string GeminiAccountStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeminiAccountDiagnostic))]
    public partial string? GeminiAccountDiagnostic { get; set; }

    public bool HasGeminiAccountDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(GeminiAccountDiagnostic);
        }
    }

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

    [ObservableProperty]
    public partial string CatalogStatus { get; set; } = "Model catalog · Unknown";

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

    partial void OnSelectedRuntimeChanged(LocalizedOption<RuntimeKind>? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(value.Value, null, null);
        }
    }

    partial void OnSelectedAiProfileChanged(LocalizedOption<Guid>? value)
    {
        if (_applyingState || value is null)
        {
            return;
        }

        var profile = _runtime.State.Preference.Profiles?.FirstOrDefault(item => item.Id == value.Value);
        var kind = profile?.Runtime ?? _runtime.State.AllRuntimes.FirstOrDefault(item => item.ProfileId == value.Value)?.Runtime
            ?? SelectedRuntime?.Value ?? RuntimeKind.Codex;
        _preferenceSave = SavePreferenceAsync(kind, null, null, value.Value);
    }

    partial void OnSelectedModelChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(
                SelectedRuntime?.Value ?? RuntimeKind.Codex, value.Id, null, SelectedAiProfile?.Value);
        }
    }

    partial void OnSelectedEffortChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(
                SelectedRuntime?.Value ?? RuntimeKind.Codex, SelectedModel?.Id, value.Id, SelectedAiProfile?.Value);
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
        _chatGeneration++;
        var commands = new IAsyncRelayCommand[]
        {
            CheckConnectionCommand, RefreshCodexCommand, RefreshGeminiCommand, RefreshRuntimeCommand,
            RefreshAiProfileCommand, AddAiProfileCommand, ReconnectAiProfileCommand,
            SignInCommand, SignInGeminiCommand, SignInRuntimeCommand,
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
        RefreshChatLocalization();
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
            var snapshots = state.AllRuntimes;
            var snapshot = state.Snapshot;
            var codex = snapshots.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex) ?? snapshot;
            AccountStatus = FormatConnectionLabel(codex, RuntimeKind.Codex);
            AccountDiagnostic = codex.Diagnostic;
            CanSignIn = CanOfferSignIn(codex);

            var gemini = snapshots.FirstOrDefault(item => item.Runtime == RuntimeKind.Gemini);
            GeminiAccountStatus = gemini is null ? Localization.Common.Unavailable : FormatConnectionLabel(gemini, RuntimeKind.Gemini);
            GeminiAccountDiagnostic = gemini?.Diagnostic;
            CanSignInGemini = gemini is not null && CanOfferSignIn(gemini);

            ConnectionStatus = Localization.Agents.ConnectionStatusFormat(
                FormatRuntimeName(snapshot.Runtime, state.Preference), FormatConnectionLabel(snapshot, snapshot.Runtime));

            if (codex.Connection != RuntimeConnection.Unknown)
            {
                IsCheckingCodex = false;
            }

            if (gemini is null || gemini.Connection != RuntimeConnection.Unknown)
            {
                IsCheckingGemini = false;
            }

            var selectable = new List<LocalizedOption<RuntimeKind>>();
            foreach (var item in snapshots)
            {
                if (selectable.All(existing => existing.Value != item.Runtime))
                {
                    selectable.Add(new LocalizedOption<RuntimeKind>(item.Runtime, FormatRuntimeName(item.Runtime, state.Preference)));
                }
            }

            if (selectable.All(existing => existing.Value != state.Preference.Runtime))
            {
                selectable.Add(new LocalizedOption<RuntimeKind>(
                    state.Preference.Runtime, FormatRuntimeName(state.Preference.Runtime, state.Preference)));
            }

            SelectableRuntimes = selectable;
            SelectedRuntime = selectable.FirstOrDefault(item => item.Value == state.Preference.Runtime);

            var profileOptions = new List<LocalizedOption<Guid>>();
            foreach (var item in snapshots)
            {
                if (item.ProfileId is not { } pid)
                {
                    continue;
                }

                if (profileOptions.All(existing => existing.Value != pid))
                {
                    profileOptions.Add(new LocalizedOption<Guid>(pid, FormatSnapshotName(item, state.Preference)));
                }
            }

            SelectableAiProfiles = profileOptions;
            var activeProfileId = snapshot.ProfileId ?? state.Preference.SelectedProfileId;
            SelectedAiProfile = profileOptions.FirstOrDefault(item => item.Value == activeProfileId)
                ?? profileOptions.FirstOrDefault();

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
            ConnectedAiItems = BuildConnectedAiItems(snapshots, state.Preference);
            RuntimeUsageIndicators = BuildRuntimeIndicators(snapshots, state.Preference);
            RuntimeUsageIndicatorGroups = BuildRuntimeIndicatorGroups(RuntimeUsageIndicators);
            UsagePopupSections = BuildUsagePopupSections(snapshots, state.Preference);
            var fallbackTooltip = IsCheckingRuntime
                ? Localization.Agents.CheckingRuntime
                : Localization.StatusBar.NoConnectedRuntimes;
            UsageBarTooltip = RuntimeUsageIndicators.Count > 0
                ? string.Join(Environment.NewLine + Environment.NewLine, RuntimeUsageIndicators.Select(item => item.Tooltip))
                : fallbackTooltip;
            DispatchStatus = state.PreferenceError ?? state.DispatchDiagnostic ?? Localization.Agents.DispatchAvailable;
            CanRun = state.CanRunManually;
        }
        finally
        {
            _applyingState = false;
        }
    }

    private static bool CanOfferSignIn(RuntimeSnapshot snapshot)
    {
        return snapshot.Connection is RuntimeConnection.SignInRequired
            or RuntimeConnection.UnsupportedAuthentication or RuntimeConnection.Failed;
    }

    private static string FormatRuntimeName(RuntimeKind kind, RuntimePreference? preference = null)
    {
        if (preference?.GetDisplayName(kind) is { } custom)
        {
            return custom;
        }

        return FormatDefaultRuntimeName(kind);
    }

    private static string FormatDefaultRuntimeName(RuntimeKind kind)
    {
        return kind switch
        {
            RuntimeKind.Codex => Localization.Agents.Codex,
            RuntimeKind.ClaudeCode => Localization.Agents.ClaudeCode,
            RuntimeKind.Gemini => Localization.Agents.Gemini,
            RuntimeKind.Antigravity => Localization.Agents.Antigravity,
            _ => kind.ToString(),
        };
    }

    private static string FormatSnapshotName(RuntimeSnapshot snapshot, RuntimePreference? preference = null)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.ProfileName))
        {
            return snapshot.ProfileName;
        }

        return FormatRuntimeName(snapshot.Runtime, preference);
    }

    private List<ConnectedAiItem> BuildConnectedAiItems(IReadOnlyList<RuntimeSnapshot> snapshots, RuntimePreference preference)
    {
        var items = new List<ConnectedAiItem>(snapshots.Count);
        var profiles = preference.Profiles ?? [];
        foreach (var snapshot in snapshots)
        {
            var profile = snapshot.ProfileId is { } id
                ? profiles.FirstOrDefault(item => item.Id == id)
                : null;
            var isIsolated = profile is { IsDefaultProfile: false, };
            if (snapshot.Connection != RuntimeConnection.Connected && !isIsolated)
            {
                continue;
            }

            var profileId = snapshot.ProfileId ?? profile?.Id ?? Guid.Empty;
            var defaultName = FormatDefaultRuntimeName(snapshot.Runtime);
            var providerDetail = string.IsNullOrWhiteSpace(snapshot.Plan)
                ? defaultName
                : $"{defaultName} · {snapshot.Plan}";
            var rawProfileName = string.IsNullOrWhiteSpace(snapshot.ProfileName) ? null : snapshot.ProfileName.Trim();
            var isCustomName = rawProfileName is not null
                && !string.Equals(rawProfileName, defaultName, StringComparison.OrdinalIgnoreCase);
            var accountName = string.IsNullOrWhiteSpace(snapshot.AccountName) ? null : snapshot.AccountName.Trim();

            string displayName;
            string subtitle;
            string? providerDetailLine;
            if (isCustomName && accountName is not null)
            {
                displayName = rawProfileName!;
                subtitle = accountName;
                providerDetailLine = providerDetail;
            }
            else if (accountName is not null)
            {
                displayName = accountName;
                subtitle = providerDetail;
                providerDetailLine = null;
            }
            else
            {
                displayName = rawProfileName ?? defaultName;
                subtitle = providerDetail;
                providerDetailLine = null;
            }

            var isChecking = _checkingProfiles.Contains(profileId)
                || (snapshot.Runtime == RuntimeKind.Gemini ? IsCheckingGemini : IsCheckingCodex);
            var isConnected = snapshot.Connection == RuntimeConnection.Connected;
            items.Add(new(
                profileId,
                snapshot.Runtime,
                displayName,
                defaultName,
                subtitle,
                FormatConnectionLabel(snapshot, snapshot.Runtime),
                isConnected,
                !isConnected && !IsRuntimeBusy,
                isChecking,
                !IsRuntimeBusy && !isChecking,
                providerDetailLine));
        }

        return items;
    }

    private static string FormatConnectionLabel(RuntimeSnapshot snapshot, RuntimeKind kind)
    {
        return snapshot.Connection switch
        {
            RuntimeConnection.Unknown => kind == RuntimeKind.Gemini
                ? Localization.Agents.CheckingGemini
                : Localization.Agents.CheckingCodex,
            RuntimeConnection.Connected => Localization.Agents.ConnectedPlan(snapshot.Plan ?? Localization.Agents.UnknownPlan),
            RuntimeConnection.SignInRequired => Localization.Agents.SignInRequired,
            RuntimeConnection.UnsupportedAuthentication => Localization.Agents.UnsupportedAuth,
            RuntimeConnection.MissingRuntime => Localization.Agents.RuntimeUnavailable,
            _ => Localization.Agents.ConnectionFailed,
        };
    }

    private static List<RuntimeStatusItem> BuildRuntimeIndicators(
        IReadOnlyList<RuntimeSnapshot> snapshots, RuntimePreference preference)
    {
        var items = new List<RuntimeStatusItem>(snapshots.Count);
        foreach (var snapshot in snapshots.Where(item => item.Connection == RuntimeConnection.Connected))
        {
            var kind = snapshot.Runtime;
            var name = FormatSnapshotName(snapshot, preference);
            var connectionLabel = FormatConnectionLabel(snapshot, kind);
            var observed = snapshot.Usage.ObservedAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            var observedLabel = Localization.Agents.UsageObserved(snapshot.Usage.State.ToString(), observed ?? Localization.Common.Unknown);
            var buckets = snapshot.Usage.Windows
                .GroupBy(window => window.Bucket, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Key.Contains("gemini", StringComparison.OrdinalIgnoreCase)
                    || group.Key.Contains("codex", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (buckets.Length <= 1)
            {
                var layout = UsageRingLayout.FromBucketWindows(snapshot.Usage.Windows);
                var rows = snapshot.Usage.Windows.Select(FormatWindow).ToArray();
                var tooltipHeader = !string.IsNullOrWhiteSpace(snapshot.AccountName)
                    && !name.Contains(snapshot.AccountName, StringComparison.OrdinalIgnoreCase)
                    ? $"{name} ({snapshot.AccountName}) · {connectionLabel}"
                    : $"{name} · {connectionLabel}";
                var tooltipLines = new List<string>() { tooltipHeader, };
                foreach (var row in rows)
                {
                    tooltipLines.Add($"{row.Name} · {row.Percentage} · {row.Detail}");
                }

                if (rows.Length == 0 && !string.IsNullOrWhiteSpace(snapshot.Diagnostic))
                {
                    tooltipLines.Add(snapshot.Diagnostic);
                }

                tooltipLines.Add(observedLabel);
                items.Add(new(
                    kind,
                    name,
                    connectionLabel,
                    IsConnected: true,
                    IsAvailableRuntime: true,
                    IsStale: snapshot.Usage.State == ObservationState.Stale,
                    IsExhausted: snapshot.Usage.OrdinaryUsageAllowed is false,
                    IsSplit: layout.IsSplit,
                    PrimaryPercent: layout.PrimaryPercent,
                    SecondaryPercent: layout.SecondaryPercent,
                    Tooltip: string.Join(Environment.NewLine, tooltipLines),
                    ObservedLabel: observedLabel,
                    Diagnostic: snapshot.Diagnostic,
                    Windows: rows,
                    CanSignIn: false,
                    ProfileId: snapshot.ProfileId));
                continue;
            }

            foreach (var bucket in buckets)
            {
                var bucketWindows = bucket.ToArray();
                var bucketTitle = FormatBucketTitle(bucket.Key, bucketWindows[0].Name, name);
                var displayTitle = string.Equals(bucketTitle, name, StringComparison.OrdinalIgnoreCase)
                    ? name
                    : $"{name} · {bucketTitle}";
                var iconRuntime = ResolveBucketBrandRuntime(kind, bucket.Key, bucketWindows[0].Name);
                var layout = UsageRingLayout.FromBucketWindows(bucketWindows);
                var rows = bucketWindows.Select(FormatWindow).ToArray();
                var tooltipHeader = !string.IsNullOrWhiteSpace(snapshot.AccountName)
                    && !displayTitle.Contains(snapshot.AccountName, StringComparison.OrdinalIgnoreCase)
                    ? $"{displayTitle} ({snapshot.AccountName}) · {connectionLabel}"
                    : $"{displayTitle} · {connectionLabel}";
                var tooltipLines = new List<string>() { tooltipHeader, };
                foreach (var row in rows)
                {
                    tooltipLines.Add($"{row.Name} · {row.Percentage} · {row.Detail}");
                }

                tooltipLines.Add(observedLabel);
                items.Add(new(
                    iconRuntime,
                    displayTitle,
                    connectionLabel,
                    IsConnected: true,
                    IsAvailableRuntime: true,
                    IsStale: snapshot.Usage.State == ObservationState.Stale,
                    IsExhausted: snapshot.Usage.OrdinaryUsageAllowed is false,
                    IsSplit: layout.IsSplit,
                    PrimaryPercent: layout.PrimaryPercent,
                    SecondaryPercent: layout.SecondaryPercent,
                    Tooltip: string.Join(Environment.NewLine, tooltipLines),
                    ObservedLabel: observedLabel,
                    Diagnostic: snapshot.Diagnostic,
                    Windows: rows,
                    CanSignIn: false,
                    ProfileId: snapshot.ProfileId));
            }
        }

        return items;
    }

    private static List<RuntimeStatusGroup> BuildRuntimeIndicatorGroups(
        IReadOnlyList<RuntimeStatusItem> indicators)
    {
        var groups = new List<RuntimeStatusGroup>();
        var groupedByProfile = new Dictionary<Guid, List<RuntimeStatusItem>>();
        foreach (var indicator in indicators)
        {
            if (indicator.ProfileId is { } id && id != Guid.Empty)
            {
                if (!groupedByProfile.TryGetValue(id, out var list))
                {
                    list = [];
                    groupedByProfile[id] = list;
                    groups.Add(new(list));
                }

                list.Add(indicator);
            }
            else
            {
                groups.Add(new([indicator,]));
            }
        }

        return groups;
    }

    private static RuntimeKind ResolveBucketBrandRuntime(
        RuntimeKind fallback, string bucketKey, string firstWindowName)
    {
        var combined = $"{bucketKey} {firstWindowName}";
        if (combined.Contains("claude", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeKind.ClaudeCode;
        }

        if (combined.Contains("codex", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("gpt", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeKind.Codex;
        }

        if (combined.Contains("gemini", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeKind.Gemini;
        }

        return fallback;
    }

    private static List<RuntimeUsagePopupSection> BuildUsagePopupSections(
        IReadOnlyList<RuntimeSnapshot> snapshots, RuntimePreference preference)
    {
        var sections = new List<RuntimeUsagePopupSection>();
        var now = DateTimeOffset.UtcNow;
        foreach (var snapshot in snapshots.Where(item => item.Connection == RuntimeConnection.Connected))
        {
            var title = FormatSnapshotName(snapshot, preference);
            var accountParts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(snapshot.AccountName)
                && !string.Equals(snapshot.AccountName.Trim(), title, StringComparison.OrdinalIgnoreCase))
            {
                accountParts.Add(snapshot.AccountName.Trim());
            }

            if (!string.IsNullOrWhiteSpace(snapshot.Plan))
            {
                accountParts.Add(snapshot.Plan.Trim());
            }

            var accountSubtitle = accountParts.Count > 0 ? string.Join(" · ", accountParts) : null;
            if (snapshot.Usage.Windows.Count == 0)
            {
                sections.Add(new(snapshot.Runtime, title, accountSubtitle, [], Localization.Agents.NoUsageWindows));
                continue;
            }

            var buckets = snapshot.Usage.Windows
                .GroupBy(window => window.Bucket, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Key.Contains("gemini", StringComparison.OrdinalIgnoreCase)
                    || group.Key.Contains("codex", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var isStale = snapshot.Usage.State == ObservationState.Stale;
            var isExhausted = snapshot.Usage.OrdinaryUsageAllowed is false;
            var groups = new List<RuntimeUsagePopupGroup>(buckets.Length);

            foreach (var bucket in buckets)
            {
                var firstWindowName = bucket.First().Name;
                var groupTitle = buckets.Length == 1
                    ? null
                    : FormatBucketTitle(bucket.Key, firstWindowName, title);
                var rows = bucket
                    .OrderByDescending(window => window.DurationMinutes ?? -1)
                    .Select(window => CreatePopupRow(window, now, isStale, isExhausted))
                    .ToArray();
                groups.Add(new(groupTitle, rows));
            }

            sections.Add(new(snapshot.Runtime, title, accountSubtitle, groups, null));
        }

        return sections;
    }

    private static RuntimeUsagePopupRow CreatePopupRow(
        UsageWindow window, in DateTimeOffset now, bool isStale, bool isExhausted)
    {
        var remaining = UsageRingLayout.RemainingPercent(window.UsedPercent);
        var remainingText = remaining is { } value
            ? Localization.Agents.PercentLeft(
                Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : Localization.Common.Unknown;
        return new(
            FormatPopupWindowLabel(window),
            FormatResetDuration(window.ResetsAt, now),
            remainingText,
            remaining,
            isStale,
            isExhausted);
    }

    private static string FormatBucketTitle(string bucketKey, string firstName, string fallback)
    {
        var parenIndex = firstName.IndexOf(" (", StringComparison.Ordinal);
        if (parenIndex > 0)
        {
            return firstName[..parenIndex].Trim();
        }

        return string.IsNullOrWhiteSpace(bucketKey) ? fallback : bucketKey;
    }

    private static string FormatPopupWindowLabel(UsageWindow window)
    {
        return window.DurationMinutes switch
        {
            >= 7200 => Localization.Agents.WeeklyLimit,
            >= 240 and <= 360 => Localization.Agents.FiveHourLimit,
            >= 1200 and <= 1680 => Localization.Agents.DailyLimit,
            _ => window.Name,
        };
    }

    private static string? FormatResetDuration(DateTimeOffset? resetsAt, in DateTimeOffset now)
    {
        if (resetsAt is not { } target)
        {
            return null;
        }

        var remaining = target - now;
        if (remaining <= TimeSpan.Zero)
        {
            return null;
        }

        string formatted;
        if (remaining.TotalDays >= 1)
        {
            var days = (int)remaining.TotalDays;
            var hours = remaining.Hours;
            formatted = hours > 0 ? $"{days}d {hours}h" : $"{days}d";
        }
        else if (remaining.TotalHours >= 1)
        {
            var hours = (int)remaining.TotalHours;
            var minutes = remaining.Minutes;
            formatted = minutes > 0 ? $"{hours}h {minutes}m" : $"{hours}h";
        }
        else
        {
            formatted = $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))}m";
        }

        return Localization.Agents.ResetsIn(formatted);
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

    [RelayCommand]
    private void ChooseConnectProvider(RuntimeKind runtime)
    {
        ConnectDialogProvider = runtime;
    }

    public async Task RenameRuntimeAsync(RuntimeKind runtime, string? displayName)
    {
        IsRuntimeBusy = true;
        try
        {
            var next = _runtime.State.Preference.WithDisplayName(runtime, displayName);
            ApplyState(await _runtime.SetPreferenceAsync(next, CancellationToken.None).ConfigureAwait(true));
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

    public async Task RenameAiProfileAsync(Guid profileId, string? displayName)
    {
        IsRuntimeBusy = true;
        try
        {
            ApplyState(await _runtime.RenameProfileAsync(profileId, displayName, CancellationToken.None).ConfigureAwait(true));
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

    public async Task RemoveAiProfileAsync(Guid profileId)
    {
        IsRuntimeBusy = true;
        try
        {
            ApplyState(await _runtime.RemoveProfileAsync(profileId, CancellationToken.None).ConfigureAwait(true));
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
    private async Task RefreshAiProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        _checkingProfiles.Add(profileId);
        IsRuntimeBusy = true;
        ConnectedAiItems = BuildConnectedAiItems(_runtime.State.AllRuntimes, _runtime.State.Preference);
        try
        {
            var state = await Task.Run(() => _runtime.RefreshProfileAsync(profileId, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
            ApplyState(state);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Next refresh supplies current state.
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            DispatchStatus = Localization.Agents.CheckFailureDiagnostic;
        }
        finally
        {
            _checkingProfiles.Remove(profileId);
            IsRuntimeBusy = false;
            ConnectedAiItems = BuildConnectedAiItems(_runtime.State.AllRuntimes, _runtime.State.Preference);
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AddAiProfileAsync(CancellationToken cancellationToken)
    {
        var runtime = ConnectDialogProvider;
        IsRuntimeBusy = true;
        SignInStatus = runtime == RuntimeKind.Gemini
            ? Localization.Agents.StartingGeminiSignIn
            : Localization.Agents.StartingSignIn;
        try
        {
            var browser = new Progress<Uri>(uri =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                SignInUri = uri;
                OpenSignInBrowser();
            });
            var state = await _runtime.AddProfileAsync(runtime, NewAiProfileName, browser, cancellationToken)
                .ConfigureAwait(true);
            NewAiProfileName = "";
            ApplyState(state);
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
    private async Task ReconnectAiProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        IsRuntimeBusy = true;
        SignInStatus = Localization.Agents.StartingSignIn;
        try
        {
            var browser = new Progress<Uri>(uri =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                SignInUri = uri;
                OpenSignInBrowser();
            });
            ApplyState(await _runtime.ReconnectProfileAsync(profileId, browser, cancellationToken).ConfigureAwait(true));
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

    private async Task SavePreferenceAsync(
        RuntimeKind runtime, string? model, string? effort, Guid? selectedProfileId = null)
    {
        IsRuntimeBusy = true;
        try
        {
            var current = _runtime.State.Preference;
            var next = new RuntimePreference(
                runtime,
                model,
                effort,
                current.DisplayNames,
                selectedProfileId ?? current.SelectedProfileId,
                current.Profiles);
            ApplyState(await _runtime.SetPreferenceAsync(next, CancellationToken.None).ConfigureAwait(true));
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
        IsCheckingCodex = true;
        IsCheckingGemini = true;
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
            IsCheckingCodex = false;
            IsCheckingGemini = false;
            IsRuntimeBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshCodexAsync(CancellationToken cancellationToken)
    {
        IsCheckingCodex = true;
        IsRuntimeBusy = true;
        try
        {
            var state = await Task.Run(() => _runtime.RefreshAsync(RuntimeKind.Codex, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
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
            IsCheckingCodex = false;
            IsRuntimeBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshRuntimeAsync(RuntimeKind runtime, CancellationToken cancellationToken)
    {
        switch (runtime)
        {
            case RuntimeKind.Codex:
                await RefreshCodexAsync(cancellationToken).ConfigureAwait(true);
                break;

            case RuntimeKind.Gemini:
                await RefreshGeminiAsync(cancellationToken).ConfigureAwait(true);
                break;

            default:
                await CheckConnectionAsync(cancellationToken).ConfigureAwait(true);
                break;
        }
    }

    [RelayCommand]
    private async Task RefreshGeminiAsync(CancellationToken cancellationToken)
    {
        IsCheckingGemini = true;
        IsRuntimeBusy = true;
        try
        {
            var state = await Task.Run(() => _runtime.RefreshAsync(RuntimeKind.Gemini, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
            ApplyState(state);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The next refresh supplies current state.
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            GeminiAccountStatus = Localization.Agents.ConnectionFailed;
            GeminiAccountDiagnostic = Localization.Agents.CheckFailureDiagnostic;
        }
        finally
        {
            IsCheckingGemini = false;
            IsRuntimeBusy = false;
        }
    }

    private void ReportRuntimeCheckFailure()
    {
        IsCheckingCodex = false;
        IsCheckingGemini = false;
        AccountStatus = Localization.Agents.ConnectionFailed;
        ConnectionStatus = Localization.Agents.ConnectionStatusFormat(nameof(RuntimeKind.Codex), AccountStatus);
        AccountDiagnostic = Localization.Agents.CheckFailureDiagnostic;
        DispatchStatus = AccountDiagnostic;
        CanRun = false;
        CanSignIn = false;
    }

    internal static bool IsRuntimeCheckFailure(Exception exception)
    {
        return exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or NotSupportedException or TimeoutException
            or OperationCanceledException or EntryPointNotFoundException or DllNotFoundException;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        await SignInForRuntimeAsync(RuntimeKind.Codex, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SignInGeminiAsync(CancellationToken cancellationToken)
    {
        await SignInForRuntimeAsync(RuntimeKind.Gemini, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SignInRuntimeAsync(RuntimeKind runtime, CancellationToken cancellationToken)
    {
        await SignInForRuntimeAsync(runtime, cancellationToken).ConfigureAwait(true);
    }

    private async Task SignInForRuntimeAsync(RuntimeKind runtime, CancellationToken cancellationToken)
    {
        IsRuntimeBusy = true;
        SignInStatus = runtime == RuntimeKind.Gemini
            ? Localization.Agents.StartingGeminiSignIn
            : Localization.Agents.StartingSignIn;
        try
        {
            var browser = new Progress<Uri>(uri =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                SignInUri = uri;
                OpenSignInBrowser();
            });
            ApplyState(await _runtime.SignInAsync(runtime, browser, cancellationToken).ConfigureAwait(true));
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
}