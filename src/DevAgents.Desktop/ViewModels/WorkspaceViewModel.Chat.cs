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

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private readonly Dictionary<ChatContext, List<ChatFieldSuggestionCard>> _chatFieldSuggestions = [];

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

    public string ChatScopeRoleHint
    {
        get
        {
            return ChatScope switch
            {
                { IssueId: not null, } => Localization.Chat.RoleIssue,
                { TaskId: not null, } => Localization.Chat.RoleTask,
                { PreparationId: not null, } => Localization.Chat.RolePreparation,
                not null => Localization.Chat.RoleProject,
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
            return ChatMessages.Count > 0 || ChatDecisions.Count > 0 || HasPreparationQuestions
                || ActiveChatFieldSuggestions.Count > 0;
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
        if (property is nameof(Browser.SelectedProject) or nameof(Browser.IsOpen) or nameof(Browser.RootDirectory)
            or nameof(Browser.SelectedGroup) or nameof(Browser.SelectedEntry) or nameof(Browser.IsAtRoot))
        {
            var project = Browser.ProjectChatContext;
            var discussion = project is null ? Browser.AggregateChatContext : null;
            if (project?.Project != ChatScope?.Project || project?.WorkspaceId != ChatScope?.WorkspaceId || discussion != DiscussionScope)
            {
                SelectChatScope(project);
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
            if (Browser.IssueChatContext is { } context && previous != _selectedChatIssue)
            {
                SelectChatScope(context);
            }
            else if (_selectedChatIssue is null && ChatScope?.IssueId is not null)
            {
                SelectChatScope(Browser.ProjectChatContext);
            }
        }

        if (property == nameof(Browser.SelectedProjectTab))
        {
            SelectChatForProjectTab();
        }

        if (property == nameof(Browser.SelectedReview) && Browser.SelectedReview is not null
            && (Browser.SelectedProjectTab == 2 || ShowReviews))
        {
            SelectChatScope(Browser.ProjectChatContext);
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
                SelectChatScope(Browser.ProjectChatContext);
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
            if (!Browser.IsRestoringTaskSelection
                && _selectedChatPreparation is not null && previous != _selectedChatPreparation)
            {
                OpenPreparationChat();
            }
            else if (!Browser.IsRestoringTaskSelection && _selectedChatPreparation is null && previous is not null
                && ChatScope is null)
            {
                SelectChatForProjectTab();
            }
        }

        if (property is not (nameof(Browser.SelectedTask) or nameof(Browser.SelectedPreparation)))
        {
            return;
        }

        RefreshChatScopeTitle();
    }

    private void SelectChatForProjectTab()
    {
        if (Browser.SelectedProjectTab == 1 && Browser.IsTaskDetailOpen && Browser.SelectedTask is not null)
        {
            OpenTaskChat();
            return;
        }

        SelectChatScope(Browser.IssueChatContext ?? Browser.ProjectChatContext);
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
        SelectChatScopeCore(context, context is null ? Browser.AggregateChatContext : null, refresh);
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

        _chatGeneration++;
        CancelInteractiveChat();
        Prompt = "";
        ChatMessages = [];
        ChatDecisions = [];
        ChatDiagnostic = "";
        CancelRevision();
        ChatScope = context;
        DiscussionScope = discussion;
        _hasCustomRunStatus = false;
        RunStatus = Localization.Common.Idle;
        PublishActiveChatFieldSuggestions();
        RefreshChatScopeTitle();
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
            not null => Localization.Chat.ProjectChatTitle,
            _ when DiscussionScope is { WorkspacePath: null, } => Localization.Chat.ApplicationChatTitle,
            _ when DiscussionScope is { GroupPath: not null, } => Localization.Chat.GroupChatTitle,
            _ => Localization.Chat.WorkspaceChatTitle,
        };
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

        return name;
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
            if (DiscussionScope == discussion)
            {
                Prompt = "";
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

        Prompt = "";
        CancelRevision();
        _chatFieldSuggestions.Remove(scope);
        PublishActiveChatFieldSuggestions();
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
            await RefreshAggregateChatAsync(discussion, cancellationToken).ConfigureAwait(true);
            return;
        }

        if ((ChatScope ?? Browser.WorkspaceChatContext) is not { } context)
        {
            return;
        }

        var generation = _chatGeneration;
        var readGeneration = ++_chatReadGeneration;
        try
        {
            var snapshot = await Task.Run(() => _chat.ReadAsync(context, cancellationToken), cancellationToken).ConfigureAwait(true);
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
        SendChatCommand.Cancel();
        PrepareIssueCommand.Cancel();
        ReviseTaskCommand.Cancel();
        ClarifyPreparationCommand.Cancel();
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

    private async Task SendChatIntentAsync(ChatIntent intent, CancellationToken cancellationToken)
    {
        if (!CanSendChat)
        {
            return;
        }

        if (DiscussionScope is { } discussion && intent == ChatIntent.Discuss)
        {
            await SendAggregateChatAsync(discussion, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (ChatScope is not { } scope)
        {
            return;
        }

        var proposal = _revisionTarget;
        var text = Prompt;
        IsSendingChat = true;
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();
        bool completed;
        try
        {
            completed = await RunChatActionAsync(scope, token => _chat.SendAsync(scope, text, intent, proposal?.Id,
                proposal?.Revision, token), cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsSendingChat = false;
            RefreshActiveAgentWork();
            RebuildActiveChatSessionItems();
        }

        if (completed)
        {
            MarkChatScopeUnread(scope);
        }
        else
        {
            _ = RefreshActiveChatSessionsAsync(CancellationToken.None);
        }

        if (!completed || ChatScope != scope)
        {
            return;
        }

        Prompt = "";
        CancelRevision();
        if (intent != ChatIntent.ClarifyPreparation)
        {
            return;
        }

        await Browser.RefreshTaskDataAsync().ConfigureAwait(true);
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