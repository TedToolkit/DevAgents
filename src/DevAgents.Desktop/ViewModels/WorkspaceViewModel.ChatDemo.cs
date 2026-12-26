// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ChatDemo.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private readonly bool _chatDemoEnabled = DetectChatDemoEnabled();

    private readonly Dictionary<ChatConversationKey, IReadOnlyList<ChatMessage>> _demoConversations = [];

    private static bool DetectChatDemoEnabled()
    {
        if (Environment.GetCommandLineArgs().Any(arg => string.Equals(arg, "--chat-demo", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var exeDirectory = Path.GetDirectoryName(Environment.ProcessPath);
        return (!string.IsNullOrWhiteSpace(exeDirectory) && File.Exists(Path.Combine(exeDirectory, "chat-demo.marker")))
            || File.Exists(Path.Combine(AppContext.BaseDirectory, "chat-demo.marker"));
    }

    private void InitializeChatDemoIfEnabled()
    {
        if (!_chatDemoEnabled)
        {
            return;
        }

        var key = CurrentConversationKey;
        if (!key.IsValid)
        {
            return;
        }

        var isChinese = IsDemoChinese();
        var now = DateTimeOffset.UtcNow;
        var questions = isChinese
            ? new ChatQuestion[]
            {
                new("focus", "先处理哪个阻塞项？",
                [
                    new("先修 AOT 序列化警告", "补全 ChatJsonContext 后触发增量检查", IsRecommended: true),
                    new("先重跑超时单测确认", null),
                ]),
                new("verify", "验证范围需要包含哪些？",
                [
                    new("Targeted 单元测试", null, IsRecommended: true),
                    new("全量 verify.ps1", null),
                ], AllowMultiple: true),
                new("publish", "修复后直接推送 PR 吗？",
                [
                    new("直接推送并更新 PR", null, IsRecommended: true),
                    new("先本地留着让我看一眼", null),
                ]),
            }
            :
            [
                new("focus", "Which blocker should we tackle first?",
                [
                    new("Fix AOT serialization warning", "Update ChatJsonContext and re-run check", IsRecommended: true),
                    new("Re-run the timed-out unit test", null),
                ]),
                new("verify", "Which checks should run after?",
                [
                    new("Targeted unit tests", null, IsRecommended: true),
                    new("Full verify.ps1", null),
                ], AllowMultiple: true),
                new("publish", "Push to the PR once green?",
                [
                    new("Push and update the PR", null, IsRecommended: true),
                    new("Keep local for my review first", null),
                ]),
            ];

        var ownerPrompt = isChinese
            ? "Review !4 有几个阻塞项，帮我看下怎么推进？"
            : "Review !4 has a few blockers. How should we move forward?";
        var agentReply = isChinese
            ? "有 3 个点需要你拍板，定好我就直接继续。"
            : "I need your call on 3 quick points before moving ahead.";

        var settingsEvent = new ChatActionEvent(
            ChatEventKind.Info,
            isChinese ? "已更新 Settings 配置" : "Updated Settings",
            Details:
            [
                new("AgentRole.Chat", "Gemini", "Codex"),
                new("IssueSyncInterval", "120s", "60s"),
            ]);

        ChatMessage[] seeded =
        [
            new(Guid.NewGuid(), now.AddMinutes(-2), "Owner", ownerPrompt),
            new(Guid.NewGuid(), now.AddMinutes(-1), "Harness", settingsEvent.Summary, ActionEvent: settingsEvent),
            new(Guid.NewGuid(), now, "Agent", agentReply, "demo-run-1", questions),
        ];

        _demoConversations[key] = seeded;
        ApplyDemoMessages(key, seeded);

        var tasksUnreadKey = ChatConversationKey.FromAggregate(new AggregateChatScope(Tab: ChatTabKind.Tasks));
        var unreadReply = isChinese
            ? "Tasks 队列里的 &2 已就绪，随时可以开始。"
            : "Task &2 in the queue is ready whenever you are.";
        ChatMessage[] tasksSeeded =
        [
            new(Guid.NewGuid(), now.AddMinutes(-2), "Agent", unreadReply, "demo-run-2"),
        ];
        _demoConversations[tasksUnreadKey] = tasksSeeded;
        _aggregateChatCache[tasksUnreadKey] = new(tasksUnreadKey.Aggregate!, tasksSeeded, [], false);
        MarkChatKeyUnread(tasksUnreadKey);
    }

    private static bool IsDemoChinese()
    {
        return CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyDemoMessages(in ChatConversationKey key, IReadOnlyList<ChatMessage> messages)
    {
        if (key.Project is { } projectScope)
        {
            _projectChatCache[key] = new(projectScope, messages, [], [], false);
        }
        else if (key.Aggregate is { } aggScope)
        {
            _aggregateChatCache[key] = new(aggScope, messages, [], false);
        }

        if (CurrentConversationKey != key)
        {
            return;
        }

        ChatMessages = messages;
        RefreshConversationPresentation();
    }

    private bool TryApplyDemoRefresh(in ChatConversationKey key)
    {
        if (!_chatDemoEnabled)
        {
            return false;
        }

        if (!_demoConversations.TryGetValue(key, out var messages))
        {
            return true;
        }

        ApplyDemoMessages(key, messages);
        return true;
    }

    private async Task SendDemoChatAsync(ChatConversationKey key, string text, CancellationToken cancellationToken)
    {
        if (_inFlightChats.ContainsKey(key))
        {
            return;
        }

        _stoppedChats.Remove(key);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var optimistic = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", text);
        var scopeTitle = key.Project is { } p ? DescribeChatScope(p) : DescribeAggregateTitle(key.Aggregate!);
        var projectLabel = key.Project is { } proj
            ? AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(proj.Project))
            : DescribeAggregateProjectLabel(key.Aggregate!);
        var icon = key.Project is { } ctx ? IconForContext(ctx) : MaterialIconKind.ForumOutline;

        _inFlightChats[key] = new(cts, optimistic, DateTimeOffset.UtcNow, scopeTitle, projectLabel, icon);
        if (Prompt == text)
        {
            Prompt = "";
        }

        _chatDrafts.Remove(key);
        var existing = _demoConversations.TryGetValue(key, out var current) ? current : [];
        ChatMessage[] withOwner = [.. existing, optimistic,];
        _demoConversations[key] = withOwner;
        ApplyDemoMessages(key, withOwner);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        await RunDemoReplyCoreAsync(key, text, withOwner, cts, 2200).ConfigureAwait(true);
    }

    private async Task ContinueDemoChatAsync(ChatConversationKey key, string originalPrompt, CancellationToken cancellationToken)
    {
        if (_inFlightChats.ContainsKey(key))
        {
            return;
        }

        var existing = _demoConversations.TryGetValue(key, out var current) ? current : [];
        if (existing.Count > 0 && existing[^1].ActionEvent is { Kind: ChatEventKind.Warning, })
        {
            existing = existing.Take(existing.Count - 1).ToArray();
            _demoConversations[key] = existing;
        }

        var lastOwner = existing.LastOrDefault(item => string.Equals(item.Author, "Owner", StringComparison.OrdinalIgnoreCase))
            ?? new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", originalPrompt);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var scopeTitle = key.Project is { } p ? DescribeChatScope(p) : DescribeAggregateTitle(key.Aggregate!);
        var projectLabel = key.Project is { } proj
            ? AgentActivityPresentation.ShortProjectName(Browser.ChatProjectName(proj.Project))
            : DescribeAggregateProjectLabel(key.Aggregate!);
        var icon = key.Project is { } ctx ? IconForContext(ctx) : MaterialIconKind.ForumOutline;

        _inFlightChats[key] = new(cts, lastOwner, DateTimeOffset.UtcNow, scopeTitle, projectLabel, icon);
        ApplyDemoMessages(key, existing);
        SyncCurrentConversationBusyState();
        RefreshConversationPresentation();
        RefreshActiveAgentWork();
        RebuildActiveChatSessionItems();

        await RunDemoReplyCoreAsync(key, originalPrompt, existing, cts, 1600).ConfigureAwait(true);
    }

    private async Task RunDemoReplyCoreAsync(
        ChatConversationKey key,
        string promptText,
        IReadOnlyList<ChatMessage> baseMessages,
        CancellationTokenSource cts,
        int delayMs)
    {
        try
        {
            await Task.Delay(delayMs, cts.Token).ConfigureAwait(true);
            var isChinese = IsDemoChinese();
            var wantsQuestions = promptText.Contains("问题", StringComparison.OrdinalIgnoreCase)
                || promptText.Contains("question", StringComparison.OrdinalIgnoreCase)
                || promptText.Contains('?', StringComparison.Ordinal)
                || promptText.Contains('？', StringComparison.Ordinal);
            ChatMessage reply;
            if (wantsQuestions)
            {
                var followUp = isChinese
                    ? new ChatQuestion[]
                    {
                        new("mode", "希望怎么处理这一步？",
                        [
                            new("按推荐方案直接执行", null, IsRecommended: true),
                            new("先只出草案给我看", null),
                        ]),
                    }
                    :
                    [
                        new("mode", "How should we proceed?",
                        [
                            new("Apply the recommended approach", null, IsRecommended: true),
                            new("Show a draft first", null),
                        ]),
                    ];
                reply = new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent",
                    isChinese ? "收到，选一下怎么处理：" : "Got it—pick how you'd like to proceed:",
                    "demo-run-next", followUp);
            }
            else
            {
                var replyText = isChinese
                    ? "明白，我这就按你的决定推进；有新进展会在状态栏提醒你。"
                    : "Got it, moving ahead with your choice. I'll ping the status bar once there's an update.";
                reply = new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", replyText, "demo-run-next");
            }

            var issueEvent = new ChatActionEvent(
                ChatEventKind.Success,
                isChinese ? "已发布 Issue" : "Published Issue",
                "#73",
                new Uri("https://github.com/TedToolkit/DevAgents/issues/73"),
                Details:
                [
                    new(isChinese ? "标题" : "Title", "Redesign right-side Chat pane"),
                ]);
            var eventMessage = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Harness",
                issueEvent.Summary, ActionEvent: issueEvent);

            ChatMessage[] updated = wantsQuestions
                ? [.. baseMessages, reply,]
                : [.. baseMessages, eventMessage, reply,];
            _demoConversations[key] = updated;
            ApplyDemoMessages(key, updated);
            if (!ShowChat || CurrentConversationKey != key)
            {
                MarkChatKeyUnread(key);
            }
        }
        catch (OperationCanceledException)
        {
            _stoppedChats[key] = new(promptText, ChatIntent.Discuss, null, DateTimeOffset.UtcNow);
            var isChinese = IsDemoChinese();
            var stoppedEvent = new ChatActionEvent(
                ChatEventKind.Warning,
                isChinese ? "已停止生成" : "Response stopped");
            ChatMessage[] stoppedMessages =
            [
                .. baseMessages,
                new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Harness", stoppedEvent.Summary, ActionEvent: stoppedEvent),
            ];
            _demoConversations[key] = stoppedMessages;
            ApplyDemoMessages(key, stoppedMessages);
        }
        finally
        {
            _inFlightChats.Remove(key);
            cts.Dispose();
            if (CurrentConversationKey == key)
            {
                SyncCurrentConversationBusyState();
                RefreshConversationPresentation();
            }

            RefreshActiveAgentWork();
            RebuildActiveChatSessionItems();
        }
    }
}