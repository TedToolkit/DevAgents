// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Chat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using Avalonia.Collections;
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
    private readonly ChatConversationStore _chatStore = new();

    private readonly AvaloniaList<ChatMessageItem> _visibleChatMessages = [];

    private long _chatGeneration;

    private long _chatReadGeneration;

    private bool _chatRefreshQueued;

    private ChatDecision? _revisionTarget;

    private int? _selectedChatTask;

    private Guid? _selectedChatPreparation;

    private int? _selectedChatIssue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseChat))]
    [NotifyPropertyChangedFor(nameof(HasPendingChatInteraction))]
    [NotifyPropertyChangedFor(nameof(CanTypeChatInput))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(ShowRetryPreparationAction))]
    [NotifyPropertyChangedFor(nameof(PreparationQuestions))]
    [NotifyPropertyChangedFor(nameof(HasPreparationQuestions))]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    [NotifyPropertyChangedFor(nameof(CanAddDeliveryFeedback))]
    public partial ChatContext? ChatScope { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseChat))]
    [NotifyPropertyChangedFor(nameof(HasPendingChatInteraction))]
    [NotifyPropertyChangedFor(nameof(CanTypeChatInput))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    public partial AggregateChatScope? DiscussionScope { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    public partial IReadOnlyList<ChatFieldSuggestionCard> ActiveChatFieldSuggestions { get; set; } = [];

    [ObservableProperty]
    public partial string ChatScopeTitle { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(CanConfirmProject))]
    [NotifyPropertyChangedFor(nameof(ProjectApprovalDisabledReason))]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContent))]
    [NotifyPropertyChangedFor(nameof(HasProjectPlan))]
    [NotifyPropertyChangedFor(nameof(ShowProjectReview))]
    [NotifyPropertyChangedFor(nameof(CanConfirmProject))]
    [NotifyPropertyChangedFor(nameof(ProjectApprovalDisabledReason))]
    [NotifyPropertyChangedFor(nameof(CanEditProjectLocation))]
    [NotifyPropertyChangedFor(nameof(ProjectApprovalLabel))]
    public partial IReadOnlyList<ChatMessage> ChatMessages { get; set; } = [];

    public IReadOnlyList<ChatMessageItem> VisibleChatMessages
    {
        get
        {
            return _visibleChatMessages;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingChatInteraction))]
    [NotifyPropertyChangedFor(nameof(CanTypeChatInput))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    public partial ChatQuestionCardViewModel? ActiveChatQuestionCard { get; set; }

    [ObservableProperty]
    public partial bool IsCurrentConversationWaiting { get; set; }

    [ObservableProperty]
    public partial RuntimeKind WaitingChatRuntime { get; set; } = RuntimeKind.Codex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWaitingChatFallbackRobot))]
    public partial bool HasWaitingChatRuntime { get; set; }

    public bool ShowWaitingChatFallbackRobot
    {
        get
        {
            return !HasWaitingChatRuntime;
        }
    }

    [ObservableProperty]
    public partial string WaitingChatAvatarTooltip { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWaitingChatModelDisplay))]
    public partial string WaitingChatModelDisplayText { get; set; } = "";

    public bool HasWaitingChatModelDisplay
    {
        get
        {
            return !string.IsNullOrWhiteSpace(WaitingChatModelDisplayText);
        }
    }

    [ObservableProperty]
    public partial string WaitingChatHoverMetaLabel { get; set; } = "";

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
    [NotifyPropertyChangedFor(nameof(CanTypeChatInput))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(InteractiveStatus))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(CanEditProjectLocation))]
    [NotifyPropertyChangedFor(nameof(CanConfirmProject))]
    [NotifyPropertyChangedFor(nameof(ProjectApprovalDisabledReason))]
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
    [NotifyPropertyChangedFor(nameof(HasPendingChatInteraction))]
    [NotifyPropertyChangedFor(nameof(CanTypeChatInput))]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    [NotifyPropertyChangedFor(nameof(SendChatDisabledReason))]
    [NotifyPropertyChangedFor(nameof(ActiveChatPromptPlaceholder))]
    public partial string RevisionTargetTitle { get; set; } = "";

    partial void OnChatDecisionsChanged(IReadOnlyList<ChatDecisionItem> value)
    {
        _ = value;
        NotifyChatLifecycleChanged();
    }

    partial void OnChatScopeChanged(ChatContext? value)
    {
        ExitFeedback();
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

    public bool ShowRetryPreparationAction
    {
        get
        {
            return Browser.CanRetryPreparation && ChatScope?.PreparationId is not null;
        }
    }

    public bool HasPendingChatInteraction
    {
        get
        {
            return !IsRevisingProposal && (ActiveChatQuestionCard is not null || HasPendingChatDecisions);
        }
    }

    public bool CanTypeChatInput
    {
        get
        {
            return CanUseChat && !IsChatBusy && !HasPendingChatInteraction;
        }
    }

    public bool CanSendChat
    {
        get
        {
            return CanTypeChatInput && !IsDictating && !IsAddingChatImages
                && (!ShowProjectPlanner || ProjectPlanner?.Destination is not null)
                && (!string.IsNullOrWhiteSpace(Prompt) || ChatImages.Any(image => image.Annotations.Count > 0)
                    || (IsChatSessionActive && SelectedChatMode?.IsZeroTyping == true && !IsRevisingProposal));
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

            if (IsChatBusy)
            {
                return Localization.Disabled.ChatBusy;
            }

            if (ShowProjectPlanner && ProjectPlanner?.Destination is null)
            {
                return ProjectPlanner?.Hint ?? Localization.Chat.ProjectChooseLocation;
            }

            return HasPendingChatInteraction
                ? Localization.Disabled.ChatPendingInteraction
                : Localization.Disabled.ChatEnterPrompt;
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
                if (!ShowChat && _chatStore.InFlight.Count == 0)
                {
                    continue;
                }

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
            if (Browser.SelectedProjectTab == ProjectTabIndex.ISSUES && Browser.IssueChatContext is { } context
                && previous != _selectedChatIssue)
            {
                SelectChatScope(context);
            }
            else if (Browser.SelectedProjectTab == ProjectTabIndex.ISSUES && _selectedChatIssue is null && ChatScope?.IssueId is not null)
            {
                SelectChatForProjectTab();
            }
        }

        if (property is nameof(Browser.SelectedProjectTab) or nameof(Browser.IsIssueDetailOpen)
            or nameof(Browser.IsTaskDetailOpen) or nameof(Browser.IsReviewDetailOpen))
        {
            SelectChatForProjectTab();
        }

        if (property == nameof(Browser.SelectedReview) && (Browser.SelectedProjectTab == ProjectTabIndex.REVIEWS || ShowReviews))
        {
            SelectChatForProjectTab();
        }

        if (property == nameof(Browser.SelectedTask))
        {
            OnPropertyChanged(nameof(CanOpenTaskChat));
            if (FeedbackRequest.HasValue && (!Browser.IsRestoringTaskSelection || Browser.SelectedTask is not null)
                && (!Browser.AwaitingDeliveryApproval || Browser.SelectedTaskDelivery?.ApprovalRequestId != FeedbackRequest))
            {
                if (Browser.SelectedTask?.Task.Id == ChatScope?.TaskId && ChatScope?.TaskId is not null && HasFeedbackDraft)
                {
                    // Keep Enter in feedback mode until the owner explicitly chooses the current revision.
                    ChatDiagnostic = Localization.ProjectSettings.OutdatedFeedback;
                }
                else
                {
                    ExitFeedback();
                }
            }

            OnPropertyChanged(nameof(CanAddDeliveryFeedback));
            var previous = _selectedChatTask;
            _selectedChatTask = Browser.SelectedTask?.Task.Id;
            if (!Browser.IsRestoringTaskSelection && Browser.SelectedProjectTab == ProjectTabIndex.TASKS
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
            OnPropertyChanged(nameof(PreparationQuestions));
            OnPropertyChanged(nameof(HasPreparationQuestions));
            OnPropertyChanged(nameof(HasChatContent));
            var previous = _selectedChatPreparation;
            _selectedChatPreparation = Browser.SelectedPreparation?.Request.Id;
            if (!Browser.IsRestoringTaskSelection && Browser.SelectedProjectTab == ProjectTabIndex.TASKS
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

        CancelDictation();
        var previousKey = CurrentConversationKey;
        if (previousKey.IsValid)
        {
            if (string.IsNullOrEmpty(Prompt))
            {
                _chatStore.Drafts.Remove(previousKey);
            }
            else
            {
                _chatStore.Drafts[previousKey] = Prompt;
            }
        }

        _chatGeneration++;
        ChatScope = context;
        DiscussionScope = discussion;
        var nextKey = CurrentConversationKey;
        RefreshChatImages();
        Prompt = nextKey.IsValid && _chatStore.Drafts.TryGetValue(nextKey, out var draft) ? draft : "";
        ShowJumpToLatestChat = false;
        ChatDiagnostic = "";
        CancelRevision();

        if (context is not null && _chatStore.ProjectCache.TryGetValue(nextKey, out var cachedProject))
        {
            ChatMessages = cachedProject.Messages;
            ChatDecisions = cachedProject.Decisions.Reverse()
                .OrderByDescending(decision => decision.RequiresAttention())
                .Select(ToDecisionItem).ToArray();
        }
        else if (discussion is not null && _chatStore.AggregateCache.TryGetValue(nextKey, out var cachedAggregate))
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
        RefreshChatModesForCurrentScope();
        PublishActiveChatFieldSuggestions();
        RefreshChatScopeTitle();
        RefreshConversationPresentation();
        NotifyChatLifecycleChanged();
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

            _backgroundScope.Run(RefreshChatAsync);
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

    private void ApplyChatSnapshot(ChatSnapshot snapshot)
    {
        InteractiveBusy = snapshot.InteractiveBusy;
        _chatStore.ProjectCache[ChatConversationKey.FromProject(snapshot.Context)] = snapshot;
        if (snapshot.Context == ChatScope)
        {
            var hadMessages = ChatMessages.Count > 0;
            if (!ChatMessages.SequenceEqual(snapshot.Messages))
            {
                ChatMessages = snapshot.Messages;
            }

            var decisions = snapshot.Decisions.Reverse().OrderByDescending(decision => decision.RequiresAttention()).ToArray();
            if (!ChatDecisions.Select(item => item.Decision).SequenceEqual(decisions))
            {
                ChatDecisions = decisions.Select(ToDecisionItem).ToArray();
            }

            if (hadMessages && ChatMessages.Count == 0 && !HasPendingChatDecisions && CurrentConversationKey.IsValid)
            {
                _chatStore.RemoveSession(CurrentConversationKey);
                SelectedAuditBranch = null;
                AvailableAuditBranches = [];
                RefreshChatModesForCurrentScope();
            }
            else if (ChatMessages.Count > 0 && CurrentConversationKey.IsValid
                && !_chatStore.ActiveSessions.ContainsKey(CurrentConversationKey))
            {
                RefreshChatModesForCurrentScope();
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
        RefreshChatModesForCurrentScope();

        // Row equality omits computed, culture-dependent labels. Rebind them when the language changes.
        _visibleChatMessages.Clear();
        RefreshConversationPresentation();
        OnPropertyChanged(nameof(ChatEmptyHint));
        ChatDecisions = ChatDecisions.Select(item => ToDecisionItem(item.Decision)).ToArray();
        PendingDecisions = PendingDecisions.Select(item => ToDecisionItem(item.Decision)).ToArray();
        OnPropertyChanged(nameof(InteractiveStatus));
        OnPropertyChanged(nameof(SendChatDisabledReason));
    }

    private void SyncCurrentConversationBusyState()
    {
        InFlightChatRequest? inFlight = null;
        var waiting = CurrentConversationKey.IsValid
            && _chatStore.InFlight.TryGetValue(CurrentConversationKey, out inFlight);
        IsCurrentConversationWaiting = waiting;
        ApplyWaitingChatAvatar(waiting ? inFlight : null);
        IsSendingChat = waiting || _savingFeedback == CurrentConversationKey;
        IsChatBusy = IsSendingChat;
        NotifyChatLifecycleChanged();
    }

    private void RefreshConversationPresentation()
    {
        var key = CurrentConversationKey;
        InFlightChatRequest? inFlight = null;
        var waiting = key.IsValid && _chatStore.InFlight.TryGetValue(key, out inFlight);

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
                    _chatStore.ExpandedActionEventIds.Contains(message.Id),
                    (id, expanded) => _chatStore.SetActionEventExpanded(id, expanded))
                : null;
            var modeSwitch = index == ChatMessages.Count - 1 && !waiting
                ? BuildModeSwitchSuggestionViewModel(message.SuggestedModeSwitch)
                : null;
            IReadOnlyList<ChatQuestionAnswerItem>? answeredItems = null;
            string? answeredText = null;
            if (message.Questions is { Count: > 0, } && chin is null && index + 1 < ChatMessages.Count)
            {
                var nextMessage = ChatMessages[index + 1];
                if (string.Equals(nextMessage.Author, "Owner", StringComparison.OrdinalIgnoreCase))
                {
                    var nextItem = CreateChatMessageItem(nextMessage);
                    if (nextItem.HasStructuredAnswers)
                    {
                        answeredItems = nextItem.Answers;
                    }
                    else
                    {
                        answeredText = nextMessage.Text;
                    }
                }
            }

            items.Add(CreateChatMessageItem(
                message,
                questionChin: chin,
                actionEventCard: actionCard,
                modeSwitchSuggestion: modeSwitch,
                answeredItems: answeredItems,
                answeredText: answeredText));
        }

        if (waiting && inFlight is not null)
        {
            var last = ChatMessages.Count > 0 ? ChatMessages[^1] : null;
            if (last is null || !string.Equals(last.Author, "Owner", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(last.Text, inFlight.OptimisticOwnerMessage.Text, StringComparison.Ordinal))
            {
                items.Add(CreateChatMessageItem(inFlight.OptimisticOwnerMessage, isPendingOptimistic: true));
            }
        }

        if (ObservableRows.Reconcile(_visibleChatMessages, items, item => item.Message.Id, static (left, right) => left == right))
        {
            OnPropertyChanged(nameof(VisibleChatMessages));
            OnPropertyChanged(nameof(HasChatContent));
        }

        IsCurrentConversationWaiting = waiting;
        ApplyWaitingChatAvatar(waiting ? inFlight : null);
        HasStoppedChatTurn = !waiting && key.IsValid && _chatStore.Stopped.ContainsKey(key);
        ActiveChatQuestionCard = activeCard;
        NotifyChatLifecycleChanged();
    }

    private void ApplyWaitingChatAvatar(InFlightChatRequest? inFlight)
    {
        if (inFlight?.Runtime is { } runtime)
        {
            HasWaitingChatRuntime = true;
            WaitingChatRuntime = runtime;
            WaitingChatAvatarTooltip = string.IsNullOrWhiteSpace(inFlight.AvatarTooltip)
                ? runtime.ToString()
                : inFlight.AvatarTooltip;
            WaitingChatModelDisplayText = inFlight.ModelDisplayText ?? "";
            var time = inFlight.StartedAt.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
            WaitingChatHoverMetaLabel = $"{runtime} · {time}";
            return;
        }

        HasWaitingChatRuntime = false;
        WaitingChatRuntime = RuntimeKind.Codex;
        WaitingChatAvatarTooltip = Localization.Chat.Thinking;
        WaitingChatModelDisplayText = "";
        WaitingChatHoverMetaLabel = inFlight is null
            ? ""
            : inFlight.StartedAt.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
    }

    private (RuntimeKind? Runtime, string Tooltip, string ModelDisplayText) ResolveExpectedChatRuntime(
        IReadOnlyList<ChatMessage> messages)
    {
        var selection = Browser.ScopeSettings.IsScopeSettingsReady
            ? Browser.ScopeSettings.ChatAgentRole.ExpectedCandidate ?? ApplicationChatAgentRole.ExpectedCandidate
            : ApplicationChatAgentRole.ExpectedCandidate;
        if (selection?.Runtime is { } provider)
        {
            return (
                provider,
                FormatWaitingAvatarTooltip(provider, selection.ModelId, selection.ReasoningEffort),
                ChatMessageItem.FormatModelDisplay(provider, selection.ModelId, selection.ReasoningEffort));
        }

        if (messages.LastOrDefault(msg => msg.Runtime is not null) is { Runtime: { } priorRuntime, } priorMsg)
        {
            return (
                priorRuntime,
                FormatWaitingAvatarTooltip(priorRuntime, priorMsg.ModelId, priorMsg.ReasoningEffort),
                ChatMessageItem.FormatModelDisplay(priorRuntime, priorMsg.ModelId, priorMsg.ReasoningEffort));
        }

        var preference = _runtime.State.Preference;
        var profile = preference.SelectedProfileId is { } profileId
            ? _runtime.State.AllRuntimes.FirstOrDefault(item => item.ProfileId == profileId)
            : null;
        var resolvedRuntime = profile?.Runtime ?? preference.Runtime;
        return (
            resolvedRuntime,
            FormatWaitingAvatarTooltip(resolvedRuntime, preference.ModelId, preference.ReasoningEffort),
            ChatMessageItem.FormatModelDisplay(resolvedRuntime, preference.ModelId, preference.ReasoningEffort));
    }

    private async Task RefineInFlightChatRuntimeAsync(ChatConversationKey key, WorkspaceSettingsScope settingsScope)
    {
        try
        {
            var settings = await _workspace.ReadScopeSettingsAsync(settingsScope, CancellationToken.None).ConfigureAwait(true);
            var assignment = settings.Effective.AgentAssignments?.FirstOrDefault(item => item.Role == AgentRole.Chat);
            if (assignment is null)
            {
                return;
            }

            var candidates = assignment.ResolveCandidates();
            if (candidates.Count == 0)
            {
                return;
            }

            var candidate = _runtime.PreviewAssignment(assignment)?.Selection ?? candidates[0];

            var profile = candidate.ProfileId is { } profileId
                ? _runtime.State.AllRuntimes.FirstOrDefault(item => item.ProfileId == profileId)
                : null;
            var resolvedRuntime = candidate.Runtime ?? profile?.Runtime ?? _runtime.State.Preference.Runtime;
            var modelId = string.IsNullOrWhiteSpace(candidate.ModelId) ? _runtime.State.Preference.ModelId : candidate.ModelId;
            var effort = string.IsNullOrWhiteSpace(candidate.ReasoningEffort)
                ? _runtime.State.Preference.ReasoningEffort
                : candidate.ReasoningEffort;
            var tooltip = FormatWaitingAvatarTooltip(resolvedRuntime, modelId, effort);
            var modelDisplay = ChatMessageItem.FormatModelDisplay(resolvedRuntime, modelId, effort);

            if (!_chatStore.InFlight.TryGetValue(key, out var existing))
            {
                return;
            }

            var updated = existing with
            {
                Runtime = resolvedRuntime,
                AvatarTooltip = tooltip,
                ModelDisplayText = modelDisplay,
            };
            _chatStore.InFlight[key] = updated;
            if (CurrentConversationKey == key)
            {
                ApplyWaitingChatAvatar(updated);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException
            or OperationCanceledException or ObjectDisposedException)
        {
            // Keep synchronous fallback runtime when scope settings are unavailable.
        }
    }

    private WorkspaceSettingsScope ResolveProjectChatSettingsScope(RepositoryIdentity project)
    {
        var registration = _workspace.State.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        if (registration is null)
        {
            return new(_workspace.State.Root, ProjectIdentity: project);
        }

        var name = registration.LastKnownFullName;
        var separator = name.LastIndexOf('/', StringComparison.Ordinal);
        var server = RepositoryIdentity.ServerLabel(project.Provider, project.ApiBaseUri);
        return new(
            _workspace.State.Root,
            project.Provider,
            server,
            separator > 0 ? name[..separator] : null,
            registration.ProjectStateId,
            project);
    }

    private static string FormatWaitingAvatarTooltip(RuntimeKind runtime, string? modelId, string? effort)
    {
        var model = string.IsNullOrWhiteSpace(modelId) ? null : modelId.Trim();
        var reasoning = string.IsNullOrWhiteSpace(effort) ? null : effort.Trim();
        if (model is null)
        {
            return runtime.ToString();
        }

        return reasoning is null ? $"{runtime} · {model}" : $"{runtime} · {model} ({reasoning})";
    }

    private static ChatMessageItem CreateChatMessageItem(
        ChatMessage message,
        bool isPendingOptimistic = false,
        ChatQuestionCardViewModel? questionChin = null,
        ChatActionEventViewModel? actionEventCard = null,
        ChatModeSwitchSuggestionItem? modeSwitchSuggestion = null,
        IReadOnlyList<ChatQuestionAnswerItem>? answeredItems = null,
        string? answeredText = null)
    {
        var presetLabel = message.IsPresetTrigger && message.ModeId is { } presetMode
            ? LocalizeChatModeLabel(presetMode)
            : null;
        var presetIcon = message.IsPresetTrigger && message.ModeId is { } triggerMode
            ? IconForChatMode(triggerMode)
            : MaterialIconKind.LightningBoltOutline;
        return ChatMessageItem.FromMessage(
            message,
            isPendingOptimistic: isPendingOptimistic,
            questionChin: questionChin,
            actionEventCard: actionEventCard,
            modeSwitchSuggestion: modeSwitchSuggestion,
            presetTriggerText: presetLabel,
            presetTriggerIcon: presetIcon,
            answeredItems: answeredItems,
            answeredText: answeredText);
    }
}