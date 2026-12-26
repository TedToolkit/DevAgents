// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Chat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private readonly Dictionary<ChatContext, List<ChatFieldSuggestionCard>> _chatFieldSuggestions = [];

    private readonly Dictionary<ChatConversationKey, string> _chatDrafts = [];

    private readonly Dictionary<ChatConversationKey, ChatSnapshot> _projectChatCache = [];

    private readonly Dictionary<ChatConversationKey, AggregateChatSnapshot> _aggregateChatCache = [];

    private readonly Dictionary<ChatConversationKey, InFlightChatRequest> _inFlightChats = [];

    private readonly Dictionary<ChatConversationKey, StoppedChatTurn> _stoppedChats = [];

    private readonly HashSet<Guid> _expandedActionEventIds = [];

    private long _chatGeneration;

    private long _chatReadGeneration;

    private bool _chatRefreshQueued;

    private ChatDecision? _revisionTarget;

    private int? _selectedChatTask;

    private Guid? _selectedChatPreparation;

    private int? _selectedChatIssue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseChat))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssue))]
    [NotifyPropertyChangedFor(nameof(CanReviseTask))]
    [NotifyPropertyChangedFor(nameof(CanClarifyPreparation))]
    [NotifyPropertyChangedFor(nameof(ShowPrepareIssueAction))]
    [NotifyPropertyChangedFor(nameof(ShowReviseTaskAction))]
    [NotifyPropertyChangedFor(nameof(ShowClarifyPreparationAction))]
    [NotifyPropertyChangedFor(nameof(ShowRetryPreparationAction))]
    [NotifyPropertyChangedFor(nameof(ChatScopeRoleHint))]
    [NotifyPropertyChangedFor(nameof(PreparationQuestions))]
    [NotifyPropertyChangedFor(nameof(HasPreparationQuestions))]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    [NotifyPropertyChangedFor(nameof(CanClearChat))]
    [NotifyPropertyChangedFor(nameof(ClearChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(PrepareIssueDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ReviseTaskDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ClarifyPreparationDisabledReason))]
    public partial ChatContext? ChatScope { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseChat))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(CanClearChat))]
    [NotifyPropertyChangedFor(nameof(ClearChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(PrepareIssueDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ReviseTaskDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ClarifyPreparationDisabledReason))]
    public partial AggregateChatScope? DiscussionScope { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    public partial IReadOnlyList<ChatFieldSuggestionCard> ActiveChatFieldSuggestions { get; set; } = [];

    [ObservableProperty]
    public partial string ChatScopeTitle { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssue))]
    [NotifyPropertyChangedFor(nameof(CanReviseTask))]
    [NotifyPropertyChangedFor(nameof(CanClarifyPreparation))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(PrepareIssueDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ReviseTaskDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ClarifyPreparationDisabledReason))]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    [NotifyPropertyChangedFor(nameof(CanClearChat))]
    [NotifyPropertyChangedFor(nameof(ClearChatDisabledReason))]
    public partial IReadOnlyList<ChatMessage> ChatMessages { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    public partial IReadOnlyList<ChatMessageItem> VisibleChatMessages { get; set; } = [];

    [ObservableProperty]
    public partial ChatQuestionCardViewModel? ActiveChatQuestionCard { get; set; }

    [ObservableProperty]
    public partial bool IsCurrentConversationWaiting { get; set; }

    [ObservableProperty]
    public partial bool ShowJumpToLatestChat { get; set; }

    [ObservableProperty]
    public partial string ChatEmptyHint { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    public partial IReadOnlyList<ChatDecisionItem> ChatDecisions { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingDecisionCount))]
    public partial IReadOnlyList<ChatDecisionItem> PendingDecisions { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssue))]
    [NotifyPropertyChangedFor(nameof(CanReviseTask))]
    [NotifyPropertyChangedFor(nameof(CanClarifyPreparation))]
    [NotifyPropertyChangedFor(nameof(InteractiveStatus))]
    [NotifyPropertyChangedFor(nameof(CanClearChat))]
    [NotifyPropertyChangedFor(nameof(ClearChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(PrepareIssueDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ReviseTaskDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ClarifyPreparationDisabledReason))]
    public partial bool IsChatBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InteractiveStatus))]
    public partial bool InteractiveBusy { get; set; }

    [ObservableProperty]
    public partial bool IsSendingChat { get; set; }

    [ObservableProperty]
    public partial bool HasStoppedChatTurn { get; set; }

    [ObservableProperty]
    public partial bool ShowPendingDecisions { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatDiagnostic))]
    public partial string ChatDiagnostic { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRevisingProposal))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssue))]
    [NotifyPropertyChangedFor(nameof(CanReviseTask))]
    [NotifyPropertyChangedFor(nameof(CanClarifyPreparation))]
    [NotifyPropertyChangedFor(nameof(PrepareIssueDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ReviseTaskDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ClarifyPreparationDisabledReason))]
    public partial string RevisionTargetTitle { get; set; } = "";

    partial void OnChatScopeChanged(ChatContext? value)
    {
        if (ShowChat)
        {
            MarkChatScopeRead(value);
        }
    }

    partial void OnDiscussionScopeChanged(AggregateChatScope? value)
    {
        if (ShowChat && value is not null)
        {
            MarkChatKeyRead(ChatConversationKey.FromAggregate(value));
        }
    }

    internal ChatConversationKey CurrentConversationKey
    {
        get
        {
            if (ChatScope is { } scope)
            {
                return ChatConversationKey.FromProject(scope);
            }

            return DiscussionScope is { } discussion
                ? ChatConversationKey.FromAggregate(discussion)
                : default;
        }
    }

    public bool CanUseChat
    {
        get
        {
            return ChatScope is not null || DiscussionScope is not null;
        }
    }

    public bool CanClearChat
    {
        get
        {
            return CanUseChat && !IsChatBusy && (ChatMessages.Count > 0 || ActiveChatFieldSuggestions.Count > 0);
        }
    }

    public string ClearChatDisabledReason
    {
        get
        {
            if (!CanUseChat)
            {
                return Localization.Disabled.ChatNoScope;
            }

            return IsChatBusy ? Localization.Disabled.ChatBusy : Localization.Disabled.ChatAlreadyEmpty;
        }
    }

    public bool ShowPrepareIssueAction
    {
        get
        {
            return ChatScope is { PreparationId: null, TaskId: null, Project.Provider: RepositoryPlatform.GitHub, };
        }
    }

    public bool ShowReviseTaskAction
    {
        get
        {
            return ChatScope?.TaskId is not null;
        }
    }

    public bool ShowClarifyPreparationAction
    {
        get
        {
            return ChatScope?.PreparationId is not null;
        }
    }

    public bool ShowRetryPreparationAction
    {
        get
        {
            return Browser.CanRetryPreparation && ChatScope?.PreparationId is not null;
        }
    }

    public string ChatScopeRoleHint
    {
        get
        {
            return ChatScope switch
            {
                { IssueId: not null, } => Localization.Chat.RoleIssue,
                { TaskId: not null, } => Localization.Chat.RoleTask,
                { PreparationId: not null, } => Localization.Chat.RolePreparation,
                { ReviewId: not null, } => Localization.Chat.RoleReview,
                { Tab: ChatTabKind.Tasks, } => Localization.Chat.RoleTasksTab,
                { Tab: ChatTabKind.Reviews, } => Localization.Chat.RoleReviewsTab,
                { Tab: ChatTabKind.Settings, } => Localization.Chat.RoleSettingsTab,
                { Tab: ChatTabKind.Setup, } => Localization.Chat.RoleSetupTab,
                not null => Localization.Chat.RoleProject,
                _ when DiscussionScope is { Tab: ChatTabKind.Tasks, } => Localization.Chat.RoleTasksTab,
                _ when DiscussionScope is { Tab: ChatTabKind.Reviews, } => Localization.Chat.RoleReviewsTab,
                _ when DiscussionScope is { Tab: ChatTabKind.Settings, } => Localization.Chat.RoleSettingsTab,
                _ when DiscussionScope is { WorkspacePath: null, } => Localization.Chat.RoleGlobal,
                _ when DiscussionScope is { GroupPath: not null, } => Localization.Chat.RoleGroup,
                _ when DiscussionScope is not null => Localization.Chat.RoleWorkspace,
                _ => "",
            };
        }
    }

    public bool CanSendChat
    {
        get
        {
            return CanUseChat && !IsChatBusy && !string.IsNullOrWhiteSpace(Prompt);
        }
    }

    public string SendChatDisabledReason
    {
        get
        {
            if (!CanUseChat)
            {
                return Localization.Disabled.ChatNoScope;
            }

            return IsChatBusy ? Localization.Disabled.ChatBusy : Localization.Disabled.ChatEnterPrompt;
        }
    }

    public bool CanPrepareIssue
    {
        get
        {
            return CanSendChat && !IsRevisingProposal && ChatScope?.PreparationId is null
                && ChatScope?.Project.Provider == RepositoryPlatform.GitHub;
        }
    }

    public string PrepareIssueDisabledReason
    {
        get
        {
            if (!CanSendChat)
            {
                return SendChatDisabledReason;
            }

            if (IsRevisingProposal)
            {
                return Localization.Disabled.ChatFinishRevision;
            }

            return Localization.Disabled.ChatGitHubProjectRequired;
        }
    }

    public bool CanReviseTask
    {
        get
        {
            return CanSendChat && !IsRevisingProposal && ChatScope?.TaskId is not null;
        }
    }

    public string ReviseTaskDisabledReason
    {
        get
        {
            if (!CanSendChat)
            {
                return SendChatDisabledReason;
            }

            return IsRevisingProposal ? Localization.Disabled.ChatFinishRevision : Localization.Disabled.ChatSelectTask;
        }
    }

    public bool CanClarifyPreparation
    {
        get
        {
            return CanSendChat && !IsRevisingProposal && ChatScope?.PreparationId is not null
                && Browser.SelectedPreparation?.Request.Status == PreparationStatus.NeedsInput;
        }
    }

    public string ClarifyPreparationDisabledReason
    {
        get
        {
            if (!CanSendChat)
            {
                return SendChatDisabledReason;
            }

            return IsRevisingProposal
                ? Localization.Disabled.ChatFinishRevision
                : Localization.Disabled.PreparationNotWaitingForInput;
        }
    }

    public IReadOnlyList<PreparationQuestion> PreparationQuestions
    {
        get
        {
            return Browser.SelectedPreparation?.Request is { Status: PreparationStatus.NeedsInput, } request
                && ChatScope?.PreparationId == request.Id ? request.Questions : [];
        }
    }

    public bool HasPreparationQuestions
    {
        get
        {
            return PreparationQuestions.Count > 0;
        }
    }

    public bool HasChatContent
    {
        get
        {
            return VisibleChatMessages.Count > 0 || ChatDecisions.Count > 0 || HasPreparationQuestions
                || ActiveChatFieldSuggestions.Count > 0 || IsCurrentConversationWaiting;
        }
    }

    public bool HasChatDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ChatDiagnostic);
        }
    }

    public bool IsRevisingProposal
    {
        get
        {
            return _revisionTarget is not null;
        }
    }

    public bool CanOpenIssueChat
    {
        get
        {
            return Browser.CanOpenIssueChat;
        }
    }

    public bool CanOpenTaskChat
    {
        get
        {
            return Browser.ProjectChatContext is not null && Browser.SelectedTask is { IsSample: false, };
        }
    }

    public bool CanOpenPreparationChat
    {
        get
        {
            return Browser.ProjectChatContext is not null && Browser.SelectedPreparation?.Request is { IsSample: false, };
        }
    }

    public int PendingDecisionCount
    {
        get
        {
            return PendingDecisions.Count;
        }
    }

    public string InteractiveStatus
    {
        get
        {
            return Localization.Chat.InteractiveSlot(InteractiveBusy ? "1" : "0");
        }
    }

    internal async Task MonitorChatAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_workspaceOptions.ChatRefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(true))
            {
                await RefreshChatAsync(cancellationToken).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ends with the window lifetime.
        }
    }

    private void OnBrowserChatScopeChanged(string? property)
    {
        if (property == nameof(Browser.CanRetryPreparation))
        {
            OnPropertyChanged(nameof(ShowRetryPreparationAction));
        }

        if (property is nameof(Browser.SelectedProject) or nameof(Browser.IsOpen) or nameof(Browser.RootDirectory)
            or nameof(Browser.SelectedGroup) or nameof(Browser.SelectedEntry) or nameof(Browser.IsAtRoot))
        {
            var project = Browser.ProjectChatContext;
            var discussion = project is null ? ResolveTabAggregateScope(Browser.AggregateChatContext) : null;
            if (project?.Project != ChatScope?.Project || project?.WorkspaceId != ChatScope?.WorkspaceId
                || (project is null && discussion != DiscussionScope))
            {
                SelectChatForProjectTab();
            }
            else if (property is nameof(Browser.IsOpen) or nameof(Browser.RootDirectory))
            {
                QueueChatRefresh();
            }
        }

        if (property == nameof(Browser.IssueChatContext))
        {
            OnPropertyChanged(nameof(CanOpenIssueChat));
            var previous = _selectedChatIssue;
            _selectedChatIssue = Browser.IssueChatContext?.IssueId;
            if (Browser.SelectedProjectTab == 0 && Browser.IssueChatContext is { } context && previous != _selectedChatIssue)
            {
                SelectChatScope(context);
            }
            else if (Browser.SelectedProjectTab == 0 && _selectedChatIssue is null && ChatScope?.IssueId is not null)
            {
                SelectChatForProjectTab();
            }
        }

        if (property is nameof(Browser.SelectedProjectTab) or nameof(Browser.IsIssueDetailOpen) or nameof(Browser.IsTaskDetailOpen))
        {
            SelectChatForProjectTab();
        }

        if (property == nameof(Browser.SelectedReview) && (Browser.SelectedProjectTab == 2 || ShowReviews))
        {
            SelectChatForProjectTab();
        }

        if (property == nameof(Browser.SelectedTask))
        {
            OnPropertyChanged(nameof(CanOpenTaskChat));
            var previous = _selectedChatTask;
            _selectedChatTask = Browser.SelectedTask?.Task.Id;
            if (!Browser.IsRestoringTaskSelection && Browser.SelectedProjectTab == 1
                && _selectedChatTask is not null && previous != _selectedChatTask)
            {
                OpenTaskChat();
            }
            else if (!Browser.IsRestoringTaskSelection && _selectedChatTask is null
                && (ChatScope?.TaskId is not null || (previous is not null && ChatScope is null)))
            {
                SelectChatForProjectTab();
            }
        }
        else if (property == nameof(Browser.SelectedPreparation))
        {
            OnPropertyChanged(nameof(CanOpenPreparationChat));
            OnPropertyChanged(nameof(CanClarifyPreparation));
            OnPropertyChanged(nameof(PreparationQuestions));
            OnPropertyChanged(nameof(HasPreparationQuestions));
            OnPropertyChanged(nameof(HasChatContent));
            var previous = _selectedChatPreparation;
            _selectedChatPreparation = Browser.SelectedPreparation?.Request.Id;
            if (!Browser.IsRestoringTaskSelection && Browser.SelectedProjectTab == 1
                && _selectedChatPreparation is not null && previous != _selectedChatPreparation)
            {
                OpenPreparationChat();
            }
            else if (!Browser.IsRestoringTaskSelection && _selectedChatPreparation is null && previous is not null
                && (ChatScope?.PreparationId is not null || ChatScope is null))
            {
                SelectChatForProjectTab();
            }
        }

        if (property is not (nameof(Browser.SelectedTask) or nameof(Browser.SelectedPreparation) or nameof(Browser.SelectedReview)))
        {
            return;
        }

        RefreshChatScopeTitle();
    }

    private void SelectChatForProjectTab()
    {
        if (Browser.ProjectChatContext is { } project)
        {
            SelectChatScope(ResolveTabChatContext(project));
            return;
        }

        SelectChatScopeCore(null, ResolveTabAggregateScope(Browser.AggregateChatContext), true);
    }

    private ChatContext ResolveTabChatContext(ChatContext project)
    {
        return Browser.SelectedProjectTab switch
        {
            0 when Browser.IsIssueDetailOpen && Browser.IssueChatContext is { } issueContext => issueContext,
            1 when Browser.IsTaskDetailOpen && Browser.SelectedTask is { IsSample: false, } task
                => project with { TaskId = task.Task.Id, },
            1 when !Browser.IsTaskDetailOpen && Browser.SelectedPreparation is { Request.IsSample: false, } preparation
                => project with { PreparationId = preparation.Request.Id, },
            1 => project with { Tab = ChatTabKind.Tasks, },
            2 when Browser.SelectedReview is { } review => project with { ReviewId = review.Id, },
            2 => project with { Tab = ChatTabKind.Reviews, },
            3 => project with { Tab = ChatTabKind.Settings, },
            4 => project with { Tab = ChatTabKind.Setup, },
            _ => project,
        };
    }

    private AggregateChatScope? ResolveTabAggregateScope(AggregateChatScope? scope)
    {
        if (scope is null)
        {
            return null;
        }

        var tab = Browser.SelectedProjectTab switch
        {
            1 => ChatTabKind.Tasks,
            2 => ChatTabKind.Reviews,
            3 => ChatTabKind.Settings,
            _ => (ChatTabKind?)null,
        };
        return tab is null ? scope : scope with { Tab = tab, };
    }

    private void ResetChatScope()
    {
        _chatGeneration++;
        _chatReadGeneration++;
        SelectChatScopeCore(null, null, false);
        PendingDecisions = [];
    }

    private void SelectChatScope(ChatContext? context, bool refresh = true)
    {
        SelectChatScopeCore(context, context is null ? ResolveTabAggregateScope(Browser.AggregateChatContext) : null, refresh);
    }

    private void SelectChatScopeCore(ChatContext? context, AggregateChatScope? discussion, bool refresh)
    {
        if (context == ChatScope && discussion == DiscussionScope)
        {
            RefreshChatScopeTitle();
            if (refresh)
            {
                QueueChatRefresh();
            }

            return;
        }

        var previousKey = CurrentConversationKey;
        if (previousKey.IsValid)
        {
            if (string.IsNullOrEmpty(Prompt))
            {
                _chatDrafts.Remove(previousKey);
            }
            else
            {
                _chatDrafts[previousKey] = Prompt;
            }
        }

        _chatGeneration++;
        ChatScope = context;
        DiscussionScope = discussion;
        var nextKey = CurrentConversationKey;
        Prompt = nextKey.IsValid && _chatDrafts.TryGetValue(nextKey, out var draft) ? draft : "";
        ShowJumpToLatestChat = false;
        ChatDiagnostic = "";
        CancelRevision();

        if (context is not null && _projectChatCache.TryGetValue(nextKey, out var cachedProject))
        {
            ChatMessages = cachedProject.Messages;
            ChatDecisions = cachedProject.Decisions.Reverse()
                .OrderByDescending(decision => decision.RequiresAttention())
                .Select(ToDecisionItem).ToArray();
        }
        else if (discussion is not null && _aggregateChatCache.TryGetValue(nextKey, out var cachedAggregate))
        {
            ChatMessages = cachedAggregate.Messages;
            ChatDecisions = [];
        }
        else
        {
            ChatMessages = [];
            ChatDecisions = [];
        }

        SyncCurrentConversationBusyState();
        PublishActiveChatFieldSuggestions();
        RefreshChatScopeTitle();
        RefreshConversationPresentation();
        if (!refresh)
        {
            return;
        }

        QueueChatRefresh();
    }

    private void QueueChatRefresh()
    {
        if (_chatRefreshQueued)
        {
            return;
        }

        _chatRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_chatRefreshQueued)
            {
                return;
            }

            _ = RefreshChatAsync(CancellationToken.None);
        }, DispatcherPriority.Background);
    }

    private void RefreshChatScopeTitle()
    {
        ChatScopeTitle = ChatScope switch
        {
            { IssueId: { } issue, } => Localization.Chat.IssueChatTitle(issue.ToString(CultureInfo.InvariantCulture)),
            { TaskId: { } task, } => Localization.Chat.TaskChatTitle(task.ToString(CultureInfo.InvariantCulture)),
            { PreparationId: not null, } => Localization.Chat.PreparationChatTitle,
            { ReviewId: { } review, } => Localization.Chat.ReviewChatTitle(review.ToString(CultureInfo.InvariantCulture)),
            { Tab: ChatTabKind.Tasks, } => Localization.Chat.TasksChatTitle,
            { Tab: ChatTabKind.Reviews, } => Localization.Chat.ReviewsChatTitle,
            { Tab: ChatTabKind.Settings, } => Localization.Chat.SettingsChatTitle,
            { Tab: ChatTabKind.Setup, } => Localization.Chat.SetupChatTitle,
            not null => Localization.Chat.ProjectChatTitle,
            _ when DiscussionScope is { } scope => DescribeAggregateTitle(scope),
            _ => Localization.Chat.WorkspaceChatTitle,
        };
        ChatEmptyHint = ChatScope switch
        {
            { IssueId: not null, } => Localization.Chat.EmptyHintIssues,
            { TaskId: not null, } => Localization.Chat.EmptyHintTasks,
            { PreparationId: not null, } => Localization.Chat.EmptyHintTasks,
            { ReviewId: not null, } => Localization.Chat.EmptyHintReviews,
            { Tab: ChatTabKind.Tasks, } => Localization.Chat.EmptyHintTasks,
            { Tab: ChatTabKind.Reviews, } => Localization.Chat.EmptyHintReviews,
            { Tab: ChatTabKind.Settings, } => Localization.Chat.EmptyHintSettings,
            { Tab: ChatTabKind.Setup, } => Localization.Chat.EmptyHintSetup,
            not null => Localization.Chat.EmptyHintIssues,
            _ when DiscussionScope is { Tab: ChatTabKind.Tasks, } => Localization.Chat.EmptyHintTasks,
            _ when DiscussionScope is { Tab: ChatTabKind.Reviews, } => Localization.Chat.EmptyHintReviews,
            _ when DiscussionScope is { Tab: ChatTabKind.Settings, } => Localization.Chat.EmptyHintSettings,
            _ => Localization.Chat.EmptyHintDefault,
        };
    }

    private static string DescribeAggregateTitle(AggregateChatScope scope)
    {
        return scope.Tab switch
        {
            ChatTabKind.Tasks => Localization.Chat.TasksChatTitle,
            ChatTabKind.Reviews => Localization.Chat.ReviewsChatTitle,
            ChatTabKind.Settings => Localization.Chat.SettingsChatTitle,
            _ when scope.WorkspacePath is null => Localization.Chat.ApplicationChatTitle,
            _ when scope.GroupPath is not null => Localization.Chat.GroupChatTitle,
            _ => Localization.Chat.WorkspaceChatTitle,
        };
    }

    private static string DescribeAggregateProjectLabel(AggregateChatScope scope)
    {
        if (scope.GroupPath is { } group)
        {
            return group;
        }

        if (scope.WorkspacePath is { } workspacePath)
        {
            return Path.GetFileName(workspacePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        return Localization.Common.AppName;
    }

    private string DescribeChatScope(ChatContext scope)
    {
        var name = Browser.ChatProjectName(scope.Project);
        if (scope.IssueId is { } issue)
        {
            return $"{name} › {Localization.Issues.Tab} › #{issue.ToString(CultureInfo.InvariantCulture)}";
        }

        if (scope.TaskId is { } task)
        {
            var reference = Browser.ProjectTasks.FirstOrDefault(item => item.Task.Id == task)?.Task.DisplayReference
                ?? new ProjectObjectReference(ProjectObjectKind.Task, task).ToString();
            return $"{name} › {Localization.Nav.Tasks} › {reference}";
        }

        if (scope.PreparationId is { } preparation)
        {
            var reference = Browser.PreparationRequests.FirstOrDefault(item => item.Request.Id == preparation)?.SourceLabel
                ?? preparation.ToString("N");
            return $"{name} › {Localization.Nav.Tasks} › {Localization.Chat.PreparationScope} {reference}";
        }

        if (scope.ReviewId is { } review)
        {
            return $"{name} › {Localization.Nav.Reviews} › !{review.ToString(CultureInfo.InvariantCulture)}";
        }

        return scope.Tab switch
        {
            ChatTabKind.Tasks => $"{name} › {Localization.Nav.Tasks}",
            ChatTabKind.Reviews => $"{name} › {Localization.Nav.Reviews}",
            ChatTabKind.Settings => $"{name} › {Localization.ProjectSettings.Tab}",
            ChatTabKind.Setup => $"{name} › {Localization.Setup.Tab}",
            _ => name,
        };
    }

    [RelayCommand]
    private void OpenProjectChat()
    {
        SelectChatScope(Browser.ProjectChatContext);
    }

    [RelayCommand]
    private void OpenIssueChat()
    {
        if (Browser.IssueChatContext is not { } context)
        {
            return;
        }

        SelectChatScope(context);
    }

    [RelayCommand]
    private void OpenTaskChat()
    {
        if (Browser.SelectedTask?.IsSample == true)
        {
            SelectChatScopeCore(null, null, false);
            return;
        }

        if (Browser.ProjectChatContext is not { } scope || Browser.SelectedTask is not { } task)
        {
            return;
        }

        SelectChatScope(scope with { TaskId = task.Task.Id, });
    }

    [RelayCommand]
    private void OpenPreparationChat()
    {
        if (Browser.SelectedPreparation?.Request.IsSample == true)
        {
            SelectChatScopeCore(null, null, false);
            return;
        }

        if (Browser.ProjectChatContext is not { } scope || Browser.SelectedPreparation is not { } preparation)
        {
            return;
        }

        SelectChatScope(scope with { PreparationId = preparation.Request.Id, });
    }

    [RelayCommand]
    private async Task OpenPendingDecisionAsync(ChatDecision decision)
    {
        ClearSecondaryViews();
        if (!await Browser.NavigateToChatContextAsync(decision.Context).ConfigureAwait(true))
        {
            return;
        }

        SelectChatScope(Browser.ProjectChatContext is { } project
            ? decision.Context with { WorkspaceId = project.WorkspaceId, } : decision.Context);
    }

    [RelayCommand]
    private void TogglePendingDecisions()
    {
        ShowPendingDecisions = !ShowPendingDecisions;
    }

    [RelayCommand]
    private async Task ClearChatAsync(CancellationToken cancellationToken)
    {
        if (!CanClearChat)
        {
            return;
        }

        if (DiscussionScope is { } discussion)
        {
            await RunAggregateChatActionAsync(discussion, token => _chat.ClearAggregateAsync(discussion, token), cancellationToken)
                .ConfigureAwait(true);
            var aggKey = ChatConversationKey.FromAggregate(discussion);
            _chatDrafts.Remove(aggKey);
            _aggregateChatCache.Remove(aggKey);
            _stoppedChats.Remove(aggKey);
            if (DiscussionScope == discussion)
            {
                Prompt = "";
                RefreshConversationPresentation();
            }

            return;
        }

        if (ChatScope is not { } scope)
        {
            return;
        }

        if (!await RunChatActionAsync(scope, token => _chat.ClearAsync(scope, token), cancellationToken).ConfigureAwait(true)
            || ChatScope != scope)
        {
            return;
        }

        var key = ChatConversationKey.FromProject(scope);
        _chatDrafts.Remove(key);
        _projectChatCache.Remove(key);
        _stoppedChats.Remove(key);
        Prompt = "";
        CancelRevision();
        _chatFieldSuggestions.Remove(scope);
        PublishActiveChatFieldSuggestions();
        RefreshConversationPresentation();
    }

    private void PublishActiveChatFieldSuggestions()
    {
        ActiveChatFieldSuggestions = ChatScope is { } scope && _chatFieldSuggestions.TryGetValue(scope, out var list)
            ? list.ToArray()
            : [];
    }

    private async Task RequestTaskFieldSuggestionInChatAsync(
        TaskSelectionKey key,
        string affectedArea,
        IReadOnlyList<TaskConfirmationItem> issues)
    {
        ShowChat = true;
        OpenTaskChat();
        await Browser.FlushTaskDefinitionAutoSaveAsync(CancellationToken.None).ConfigureAwait(true);
        if (ChatScope is not { } scope || scope.TaskId != key.TaskId || _tasks is null)
        {
            return;
        }

        var card = new ChatFieldSuggestionCard(Guid.NewGuid(), scope, key, affectedArea, issues);
        if (!_chatFieldSuggestions.TryGetValue(scope, out var list))
        {
            list = [];
            _chatFieldSuggestions[scope] = list;
        }

        list.Insert(0, card);
        PublishActiveChatFieldSuggestions();
        RefreshActiveAgentWork();

        try
        {
            var suggestion = await _tasks.SuggestTaskFieldFixAsync(
                key.Root, key.ProjectStateId, key.Project, key.TaskId, affectedArea, CancellationToken.None)
                .ConfigureAwait(true);
            card.Explanation = suggestion.Explanation;
            card.Options = suggestion.Options
                .Select(option => new TaskFieldSuggestionOptionItem(option, FormatSuggestionOptionPreview(option), card.Id))
                .ToArray();
        }
        catch (Exception exception) when (IsChatFailure(exception) || exception is NotSupportedException)
        {
            card.ErrorMessage = exception.Message;
        }
        finally
        {
            card.IsLoading = false;
            RefreshActiveAgentWork();
        }
    }

    private static string FormatSuggestionOptionPreview(TaskFieldSuggestionOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.SuggestedText))
        {
            return option.SuggestedText;
        }

        if (option.SuggestedList is { Count: > 0, } list)
        {
            return string.Join(Environment.NewLine, list.Select(item => $"- {item}"));
        }

        if (option.SuggestedCriteria is { Count: > 0, } criteria)
        {
            return string.Join(Environment.NewLine, criteria.Select(c => $"- **[{c.Kind}]** {c.Outcome} (`{c.Proof}`)"));
        }

        return "";
    }

    [RelayCommand]
    private void ApplyChatFieldSuggestionOption(TaskFieldSuggestionOptionItem? optionItem)
    {
        if (optionItem?.CardId is not { } cardId)
        {
            return;
        }

        var card = _chatFieldSuggestions.Values.SelectMany(list => list).FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return;
        }

        Browser.ApplyFieldSuggestionOptionToTask(card.TaskKey, card.AffectedArea, optionItem.Option);
        card.AppliedOptionLabel = optionItem.Option.Label;
    }

    [RelayCommand]
    private void DismissChatFieldSuggestion(ChatFieldSuggestionCard? card)
    {
        if (card is null || !_chatFieldSuggestions.TryGetValue(card.Context, out var list))
        {
            return;
        }

        if (!list.Remove(card))
        {
            return;
        }

        PublishActiveChatFieldSuggestions();
    }

    [RelayCommand]
    private async Task RefreshChatAsync(CancellationToken cancellationToken)
    {
        _chatRefreshQueued = false;
        if (_stopping)
        {
            return;
        }

        if (DiscussionScope is { } discussion)
        {
            if (TryApplyDemoRefresh(ChatConversationKey.FromAggregate(discussion)))
            {
                return;
            }

            await RefreshAggregateChatAsync(discussion, cancellationToken).ConfigureAwait(true);
            return;
        }

        if ((ChatScope ?? Browser.WorkspaceChatContext) is not { } context)
        {
            return;
        }

        if (TryApplyDemoRefresh(ChatConversationKey.FromProject(context)))
        {
            return;
        }

        var generation = _chatGeneration;
        var readGeneration = ++_chatReadGeneration;
        try
        {
            var snapshot = await Task.Run(() => _chat.ReadAsync(context, cancellationToken), cancellationToken).ConfigureAwait(true);
            _projectChatCache[ChatConversationKey.FromProject(snapshot.Context)] = snapshot;
            if (generation == _chatGeneration && readGeneration == _chatReadGeneration)
            {
                if (IsChatBusy)
                {
                    InteractiveBusy = snapshot.InteractiveBusy;
                }
                else
                {
                    ApplyChatSnapshot(snapshot);
                }
            }
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (generation == _chatGeneration && readGeneration == _chatReadGeneration)
            {
                ChatDiagnostic = exception.Message;
            }
        }
    }

    private void ApplyChatSnapshot(ChatSnapshot snapshot)
    {
        InteractiveBusy = snapshot.InteractiveBusy;
        _projectChatCache[ChatConversationKey.FromProject(snapshot.Context)] = snapshot;
        if (snapshot.Context == ChatScope)
        {
            if (!ChatMessages.SequenceEqual(snapshot.Messages))
            {
                ChatMessages = snapshot.Messages;
            }

            var decisions = snapshot.Decisions.Reverse().OrderByDescending(decision => decision.RequiresAttention()).ToArray();
            if (!ChatDecisions.Select(item => item.Decision).SequenceEqual(decisions))
            {
                ChatDecisions = decisions.Select(ToDecisionItem).ToArray();
            }

            RefreshConversationPresentation();
        }

        if (!PendingDecisions.Select(item => item.Decision).SequenceEqual(snapshot.Pending))
        {
            PendingDecisions = snapshot.Pending.Select(ToDecisionItem).ToArray();
        }
    }

    private ChatDecisionItem ToDecisionItem(ChatDecision decision)
    {
        return new(decision, DescribeChatScope(decision.Context));
    }

    private void RefreshChatLocalization()
    {
        RefreshChatScopeTitle();
        OnPropertyChanged(nameof(ChatScopeRoleHint));
        OnPropertyChanged(nameof(ChatEmptyHint));
        ChatDecisions = ChatDecisions.Select(item => ToDecisionItem(item.Decision)).ToArray();
        PendingDecisions = PendingDecisions.Select(item => ToDecisionItem(item.Decision)).ToArray();
        OnPropertyChanged(nameof(InteractiveStatus));
        OnPropertyChanged(nameof(ClearChatDisabledReason));
        OnPropertyChanged(nameof(SendChatDisabledReason));
        OnPropertyChanged(nameof(PrepareIssueDisabledReason));
        OnPropertyChanged(nameof(ReviseTaskDisabledReason));
        OnPropertyChanged(nameof(ClarifyPreparationDisabledReason));
    }

    [RelayCommand]
    private void ReviseDecision(ChatDecision decision)
    {
        if (IsChatBusy || decision.Context != ChatScope)
        {
            return;
        }

        _revisionTarget = decision;
        RevisionTargetTitle = $"{decision.Title} · r{decision.Revision.ToString(CultureInfo.CurrentCulture)}";
    }

    [RelayCommand]
    private void CancelRevision()
    {
        _revisionTarget = null;
        RevisionTargetTitle = "";
    }

    [RelayCommand]
    private void CancelInteractiveChat()
    {
        var key = CurrentConversationKey;
        if (key.IsValid && _inFlightChats.TryGetValue(key, out var inFlight))
        {
            inFlight.CancellationSource.Cancel();
        }

        SendChatCommand.Cancel();
        PrepareIssueCommand.Cancel();
        ReviseTaskCommand.Cancel();
        ClarifyPreparationCommand.Cancel();
    }

    internal void CancelInFlightChat(in ChatConversationKey key)
    {
        if (!_inFlightChats.TryGetValue(key, out var inFlight))
        {
            return;
        }

        inFlight.CancellationSource.Cancel();
    }

    [RelayCommand]
    private async Task ContinueChatAsync(CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy || !CurrentConversationKey.IsValid)
        {
            return;
        }

        var key = CurrentConversationKey;
        if (!_stoppedChats.Remove(key, out var stopped))
        {
            return;
        }

        HasStoppedChatTurn = false;
        if (_chatDemoEnabled)
        {
            await ContinueDemoChatAsync(key, stopped.PromptText, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (stopped.RevisionTarget is { } target)
        {
            _revisionTarget = target;
            RevisionTargetTitle = $"{target.Title} · r{target.Revision.ToString(CultureInfo.CurrentCulture)}";
        }

        await SendChatTextAsync(Localization.Chat.ContinuePrompt, stopped.Intent, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private void DismissStoppedChat()
    {
        var key = CurrentConversationKey;
        if (!key.IsValid)
        {
            return;
        }

        _stoppedChats.Remove(key);
        HasStoppedChatTurn = false;
    }

    [RelayCommand]
    private async Task SubmitChatQuestionsAsync(CancellationToken cancellationToken)
    {
        if (ActiveChatQuestionCard is not { CanSubmit: true, } card || !CanUseChat || IsChatBusy)
        {
            return;
        }

        var answer = card.BuildAnswerText();
        if (string.IsNullOrWhiteSpace(answer))
        {
            return;
        }

        var intent = card.IsPreparationClarification ? ChatIntent.ClarifyPreparation : ChatIntent.Discuss;
        await SendChatTextAsync(answer, intent, cancellationToken).ConfigureAwait(true);
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task SendChatAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(_revisionTarget is null ? ChatIntent.Discuss : ChatIntent.ReviseProposal, cancellationToken);
    }

    [RelayCommand]
    private Task PrepareIssueAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(ChatIntent.PrepareIssue, cancellationToken);
    }

    [RelayCommand]
    private Task ReviseTaskAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(ChatIntent.ReviseTask, cancellationToken);
    }

    [RelayCommand]
    private Task ClarifyPreparationAsync(CancellationToken cancellationToken)
    {
        return SendChatIntentAsync(ChatIntent.ClarifyPreparation, cancellationToken);
    }
#pragma warning restore RCS1231

    private Task SendChatIntentAsync(ChatIntent intent, in CancellationToken cancellationToken)
    {
        if (!CanSendChat)
        {
            return Task.CompletedTask;
        }

        return SendChatTextAsync(Prompt, intent, cancellationToken);
    }

    private async Task SendChatTextAsync(string text, ChatIntent intent, CancellationToken cancellationToken)
    {
        if (!CanUseChat || IsChatBusy || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (_chatDemoEnabled && CurrentConversationKey.IsValid)
        {
            await SendDemoChatAsync(CurrentConversationKey, text, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (DiscussionScope is { } discussion && intent == ChatIntent.Discuss)
        {
            if (Prompt != text)
            {
                Prompt = text;
            }

            await SendAggregateChatAsync(discussion, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (ChatScope is not { } scope)
        {
            return;
        }

        var key = ChatConversationKey.FromProject(scope);
        if (_inFlightChats.ContainsKey(key))
        {
            return;
        }

        _stoppedChats.Remove(key);

        var proposal = _revisionTarget;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", text);
        _inFlightChats[key] = new(
            cts,
            optimistic,
            DateTimeOffset.UtcNow,
            ChatScopeTitle,
            AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(scope.Project)),
            IconForContext(scope));

        if (Prompt == text)
        {
            Prompt = "";
        }

        _chatDrafts.Remove(key);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        var completed = false;
        try
        {
            var snapshot = await _chat.SendAsync(scope, text, intent, proposal?.Id, proposal?.Revision, cts.Token)
                .ConfigureAwait(true);
            _projectChatCache[key] = snapshot;
            completed = true;
            if (CurrentConversationKey == key)
            {
                ApplyChatSnapshot(snapshot);
                CancelRevision();
                ChatDiagnostic = "";
                RunStatus = Localization.Common.Idle;
            }

            if (!ShowChat || CurrentConversationKey != key)
            {
                MarkChatKeyUnread(key);
            }

            if (intent == ChatIntent.ClarifyPreparation)
            {
                await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (cts.IsCancellationRequested)
            {
                _stoppedChats[key] = new(text, intent, proposal, DateTimeOffset.UtcNow);
                if (CurrentConversationKey == key)
                {
                    ChatDiagnostic = "";
                    RunStatus = Localization.Common.Canceled;
                }
            }
            else
            {
                if (CurrentConversationKey == key)
                {
                    ChatDiagnostic = exception.Message;
                    RunStatus = Localization.Common.Failed;
                }

                RestoreUnsentPromptOnFailure(key, text);
            }
        }
        finally
        {
            _inFlightChats.Remove(key);
            cts.Dispose();
            if (CurrentConversationKey == key)
            {
                SyncCurrentConversationBusyState();
                RefreshConversationPresentation();
                if (!completed && !_stopping)
                {
                    await RefreshChatAsync(CancellationToken.None).ConfigureAwait(true);
                }
            }

            RefreshActiveAgentWork();
            RebuildActiveChatSessionItems();
            if (!completed)
            {
                _ = RefreshActiveChatSessionsAsync(CancellationToken.None);
            }
        }
    }

    private void SyncCurrentConversationBusyState()
    {
        var waiting = CurrentConversationKey.IsValid && _inFlightChats.ContainsKey(CurrentConversationKey);
        IsCurrentConversationWaiting = waiting;
        IsSendingChat = waiting;
        IsChatBusy = waiting;
    }

    private void RestoreUnsentPromptOnFailure(in ChatConversationKey key, string text)
    {
        if (CurrentConversationKey == key)
        {
            if (string.IsNullOrWhiteSpace(Prompt))
            {
                Prompt = text;
            }

            return;
        }

        if (_chatDrafts.ContainsKey(key))
        {
            return;
        }

        _chatDrafts[key] = text;
    }

    private void RefreshConversationPresentation()
    {
        var key = CurrentConversationKey;
        InFlightChatRequest? inFlight = null;
        var waiting = key.IsValid && _inFlightChats.TryGetValue(key, out inFlight);

        ChatQuestionCardViewModel? activeCard = null;
        if (!waiting && ChatMessages.Count > 0)
        {
            var latest = ChatMessages[^1];
            if (!string.Equals(latest.Author, "Owner", StringComparison.OrdinalIgnoreCase)
                && latest.Questions is { Count: > 0, } questions)
            {
                activeCard = ActiveChatQuestionCard?.SourceMessageId == latest.Id
                    ? ActiveChatQuestionCard
                    : new(latest.Id, questions, isPreparationClarification: false);
            }
        }

        var items = new List<ChatMessageItem>(ChatMessages.Count + 1);
        for (var index = 0; index < ChatMessages.Count; index++)
        {
            var message = ChatMessages[index];
            var chin = index == ChatMessages.Count - 1 ? activeCard : null;
            var actionCard = message.ActionEvent is { } actionEvent
                ? new ChatActionEventViewModel(
                    message.Id,
                    actionEvent,
                    message.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture),
                    _expandedActionEventIds.Contains(message.Id),
                    OnActionEventExpandedChanged)
                : null;
            items.Add(ChatMessageItem.FromMessage(message, questionChin: chin, actionEventCard: actionCard));
        }

        if (waiting && inFlight is not null)
        {
            var last = ChatMessages.Count > 0 ? ChatMessages[^1] : null;
            if (last is null || !string.Equals(last.Author, "Owner", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(last.Text, inFlight.OptimisticOwnerMessage.Text, StringComparison.Ordinal))
            {
                items.Add(ChatMessageItem.FromMessage(inFlight.OptimisticOwnerMessage, isPendingOptimistic: true));
            }
        }

        VisibleChatMessages = items;
        IsCurrentConversationWaiting = waiting;
        HasStoppedChatTurn = !waiting && key.IsValid && _stoppedChats.ContainsKey(key);
        ActiveChatQuestionCard = activeCard;
    }

    private void OnActionEventExpandedChanged(Guid messageId, bool isExpanded)
    {
        if (isExpanded)
        {
            _expandedActionEventIds.Add(messageId);
            return;
        }

        _expandedActionEventIds.Remove(messageId);
    }

    [RelayCommand]
    private async Task OpenChatActionTargetAsync(ChatActionEventViewModel? item)
    {
        if (item?.Event.TargetContext is not { } targetContext)
        {
            return;
        }

        ClearSecondaryViews();
        if (!await Browser.NavigateToChatContextAsync(targetContext).ConfigureAwait(true))
        {
            return;
        }

        SelectChatScope(Browser.ProjectChatContext is { } project
            ? targetContext with { WorkspaceId = project.WorkspaceId, }
            : targetContext);
    }

    private static MaterialIconKind IconForContext(ChatContext context)
    {
        return context switch
        {
            { IssueId: not null, } => MaterialIconKind.AlertCircleOutline,
            { TaskId: not null, } => MaterialIconKind.ClipboardTextOutline,
            { PreparationId: not null, } => MaterialIconKind.FormatListChecks,
            { ReviewId: not null, } => MaterialIconKind.SourcePull,
            { Tab: ChatTabKind.Tasks, } => MaterialIconKind.ClipboardListOutline,
            { Tab: ChatTabKind.Reviews, } => MaterialIconKind.SourcePull,
            { Tab: ChatTabKind.Settings, } => MaterialIconKind.CogOutline,
            { Tab: ChatTabKind.Setup, } => MaterialIconKind.FileTreeOutline,
            _ => MaterialIconKind.FolderOutline,
        };
    }

#pragma warning disable RCS1231 // Generated command signatures require value parameters.
    [RelayCommand]
    private Task ApproveDecisionAsync(ChatDecision decision, CancellationToken cancellationToken)
    {
        return DecideAsync(decision, true, cancellationToken);
    }

    [RelayCommand]
    private Task RejectDecisionAsync(ChatDecision decision, CancellationToken cancellationToken)
    {
        return DecideAsync(decision, false, cancellationToken);
    }
#pragma warning restore RCS1231

    private async Task DecideAsync(ChatDecision decision, bool approve, CancellationToken cancellationToken)
    {
        if (!await RunChatActionAsync(decision.Context, token => _chat.DecideAsync(decision.Context, decision.Id,
                decision.Revision, approve, token), cancellationToken).ConfigureAwait(true))
        {
            return;
        }

        CancelRevision();
        await RefreshAfterDecisionAsync(decision).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RetryDecisionAsync(ChatDecision decision, CancellationToken cancellationToken)
    {
        if (!await RunChatActionAsync(decision.Context, token => _chat.RetryAsync(decision.Context, decision.Id,
                decision.Revision, token), cancellationToken).ConfigureAwait(true))
        {
            return;
        }

        await RefreshAfterDecisionAsync(decision).ConfigureAwait(true);
    }

    private async Task RefreshAfterDecisionAsync(ChatDecision decision)
    {
        if (decision.Kind == ChatDecisionKind.ReviseTask)
        {
            await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
        }
        else if (ChatDecisions.Any(item => item.Decision.Id == decision.Id && item.Decision.Revision == decision.Revision
            && item.Decision is { State: ChatDecisionState.Completed, Issue: not null, }))
        {
            await Browser.RefreshCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    private Task<bool> RunChatActionAsync(ChatContext scope, Func<CancellationToken, Task<ChatSnapshot>> action,
        in CancellationToken cancellationToken)
    {
        return scope == ChatScope ? RunChatActionCoreAsync(action, ApplyChatSnapshot, cancellationToken) : Task.FromResult(false);
    }

    private async Task<bool> RunChatActionCoreAsync<T>(Func<CancellationToken, Task<T>> action, Action<T> apply,
        CancellationToken cancellationToken)
    {
        if (_stopping || IsChatBusy)
        {
            return false;
        }

        var generation = _chatGeneration;
        _chatReadGeneration++;
        IsChatBusy = true;
        _hasCustomRunStatus = true;
        RunStatus = Localization.Common.Running;
        ChatDiagnostic = "";
        try
        {
            var snapshot = await action(cancellationToken).ConfigureAwait(true);
            if (generation != _chatGeneration)
            {
                return false;
            }

            _chatReadGeneration++;
            apply(snapshot);
            RunStatus = Localization.Common.Idle;
            return true;
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (generation == _chatGeneration)
            {
                ChatDiagnostic = exception.Message;
                RunStatus = cancellationToken.IsCancellationRequested ? Localization.Common.Canceled : Localization.Common.Failed;
            }

            return false;
        }
        finally
        {
            IsChatBusy = false;
            if (!_stopping)
            {
                await RefreshChatAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
    }

    private static bool IsChatFailure(Exception exception)
    {
        return exception is ArgumentException or IOException or InvalidDataException or InvalidOperationException
            or OperationCanceledException or UnauthorizedAccessException or JsonException or HttpRequestException;
    }
}