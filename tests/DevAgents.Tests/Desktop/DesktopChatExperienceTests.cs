// -----------------------------------------------------------------------
// <copyright file="DesktopChatExperienceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class DesktopChatExperienceTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChatEnterSendsAndShiftEnterInsertsANewLineAsync(bool expanded)
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            using var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
            var window = new MainWindow() { DataContext = model, };
            model.ShowChat = true;
            window.Show();
            try
            {
                window.SetChatEditorExpanded(expanded);
                var box = window.FindControl<TextBox>("ChatPromptBox")!;
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                box.Focus();
                PressEnter(RawInputModifiers.None);
                await Assert.That(string.IsNullOrEmpty(box.Text)).IsTrue();
                await Assert.That(chat.SentText).IsNull();
                model.Prompt = "First";
                box.CaretIndex = model.Prompt.Length;
                PressEnter(RawInputModifiers.Shift);
                await Assert.That(model.Prompt.ReplaceLineEndings("\n")).IsEqualTo("First\n");
                await Assert.That(chat.SentText).IsNull();
                box.SelectedText = "Second";
                PressEnter(RawInputModifiers.None);
                await (model.SendChatCommand.ExecutionTask ?? Task.CompletedTask).ConfigureAwait(true);
                await Assert.That(chat.SentText?.ReplaceLineEndings("\n")).IsEqualTo("First\nSecond");
                return true;
            }
            finally
            {
                window.Close();
            }

            void PressEnter(RawInputModifiers modifiers)
            {
                window.KeyPressQwerty(PhysicalKey.Enter, modifiers);
                window.KeyReleaseQwerty(PhysicalKey.Enter, modifiers);
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ChatInputOffersDictationAttachmentsAndFullPageEditingAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var window = new MainWindow();
            await Assert.That(window.FindControl<StackPanel>("SessionContent")!.Parent).IsNull();
            await Assert.That(window.FindControl<StackPanel>("SessionComposer")!.Parent).IsNull();
            await Assert.That(window.FindControl<Grid>("ChatImageViewer")!.Parent).IsNull();
            await Assert.That(window.FindControl<Button>("ExpandChatInputButton")).IsNotNull();
            await Assert.That(window.FindControl<Button>("DictateChatButton")).IsNotNull();
            await Assert.That(window.FindControl<Button>("AttachChatImageButton")).IsNotNull();
            await Assert.That(window.FindControl<ItemsControl>("ChatImageStrip")).IsNotNull();
            var actions = window.FindControl<Grid>("ChatInputActions")!;
            var microphone = window.FindControl<Button>("DictateChatButton")!;
            var send = window.FindControl<Button>("SendChatButton")!;
            await Assert.That(actions.Children.Contains(microphone)).IsTrue();
            await Assert.That(Grid.GetColumn(microphone) + 1).IsEqualTo(Grid.GetColumn(send));
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChatInputExpansionAndReaderIsolateWorkspaceUntilEscapeAsync(bool reader)
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
            var window = new MainWindow() { DataContext = model, };
            await Assert.That(window.FindControl<StackPanel>("SessionContent")!.Parent)
                .IsSameReferenceAs(window.FindControl<StackPanel>("ChatHistory"));
            await Assert.That(window.FindControl<StackPanel>("SessionComposer")!.Parent)
                .IsSameReferenceAs(window.FindControl<Grid>("ChatLayout"));
            await Assert.That(window.FindControl<Grid>("ChatImageViewer")!.Parent).IsNull();
            var box = window.FindControl<TextBox>("ChatPromptBox")!;
            var workspace = window.FindControl<SplitView>("NavigationSplitView")!;
            var navigation = window.FindControl<StackPanel>("TitleBarNavigation")!;
            var actions = window.FindControl<StackPanel>("TitleBarActions")!;
            var footer = window.FindControl<Border>("WorkspaceFooter")!;
            var showNavigation = model.ShowNavigation;
            var showChat = model.ShowChat;
            model.Prompt = "Draft";
            box.CaretIndex = 5;
            using var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText(" text"));
            await window.PasteChatDataAsync(model, model.CurrentConversationKey, data).ConfigureAwait(true);
            await Assert.That(model.Prompt).IsEqualTo("Draft text");

            if (reader)
            {
                var message = ChatMessageItem.FromMessage(new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Reply"));
                window.ShowChatReader(new ChatMessageReaderDialog(message));
                await Assert.That(window.ActiveOverlay).IsNotNull();
            }
            else
            {
                window.SetChatEditorExpanded(true);
                await Assert.That(box.IsEnabled).IsTrue();
            }

            var header = window.FindControl<StackPanel>("ExpandedChatTitleBar")!;
            await Assert.That(header.IsVisible).IsTrue();
            await Assert.That(window.FindControl<Border>("ChatReaderTitleHost")!.IsVisible).IsEqualTo(reader);
            await Assert.That(window.FindControl<TextBlock>("ChatEditorTitleBar")!.IsVisible).IsEqualTo(!reader);
            await Assert.That(workspace.IsVisible || workspace.IsEnabled).IsFalse();
            await Assert.That(navigation.IsVisible || actions.IsVisible || footer.IsVisible).IsFalse();
            PressKey(window, Key.B, DesktopShortcuts.PrimaryModifier);
            PressKey(window, Key.J, DesktopShortcuts.PrimaryModifier);
            await Assert.That(model.ShowNavigation).IsEqualTo(showNavigation);
            await Assert.That(model.ShowChat).IsEqualTo(showChat);
            PressKey(window, Key.Escape, KeyModifiers.None);
            await Assert.That(workspace.IsVisible && workspace.IsEnabled).IsTrue();
            await Assert.That(header.IsVisible).IsFalse();
            await Assert.That(navigation.IsVisible && actions.IsVisible && footer.IsVisible).IsTrue();
            await Assert.That(window.ActiveOverlay).IsNull();
            await Assert.That(model.Prompt).IsEqualTo("Draft text");
            await model.Browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static void PressKey(MainWindow window, Key key, KeyModifiers modifiers)
    {
        window.RaiseEvent(new KeyEventArgs()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers,
            Source = window,
        });
    }

    [Test]
    public async Task ChatInputRejectsUnrecognizedAndOversizedFilesAsync()
    {
        var invalid = new MemoryStream("not an image"u8.ToArray());
        await using var invalidLifetime = invalid.ConfigureAwait(false);
        await Assert.That(() => MainWindow.ReadImageAsync(invalid)).Throws<InvalidDataException>();

        var large = new MemoryStream(new byte[ChatImage.MAX_BYTES + 1]);
        await using var largeLifetime = large.ConfigureAwait(false);
        await Assert.That(() => MainWindow.ReadImageAsync(large)).Throws<InvalidDataException>();

        var png = new MemoryStream(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, });
        await using var pngLifetime = png.ConfigureAwait(false);
        var image = await MainWindow.ReadImageAsync(png).ConfigureAwait(false);
        await Assert.That(image.MediaType).IsEqualTo("image/png");
        await Assert.That(image.Content.ToArray()).IsEquivalentTo(png.ToArray());
    }

    [Test]
    public async Task ChatInputCombinesDictationEditingAndImageOnceAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var speech = new TestDictation();
            using var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, dictation: speech);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
            var window = new MainWindow() { DataContext = model, };
            var box = window.FindControl<TextBox>("ChatPromptBox")!;
            var scope = model.ChatScope;
            model.Prompt = "Explain";
            var measured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(model.DictationLevels) || !model.DictationLevels.Any(level => level > 3))
                {
                    return;
                }

                measured.TrySetResult();
            };
            var dictation = model.StartDictationCommand.ExecuteAsync(null);
            await measured.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            await Assert.That(model.IsDictating).IsTrue();
            await Assert.That(model.CanSendChat).IsFalse();
            model.StopDictationCommand.Execute(null);
            await dictation.ConfigureAwait(true);
            await Assert.That(model.Prompt).IsEqualTo("Explain this screenshot");
            await Assert.That(chat.SentText).IsNull();
            var image = new ChatImage("image/png", new byte[] { 1, 2, 3, });
            model.AttachChatImage(image, new RenderTargetBitmap(new Avalonia.PixelSize(8, 8)));
            var second = new ChatImage("image/jpeg", new byte[] { 4, 5, 6, });
            model.AttachChatImage(image, new RenderTargetBitmap(new Avalonia.PixelSize(8, 8)));
            model.AttachChatImage(second, new RenderTargetBitmap(new Avalonia.PixelSize(8, 8)));
            var first = model.ChatImages[0];
            model.RemoveChatImageCommand.Execute(model.ChatImages[1]);
            await Assert.That(model.ChatImages.Count).IsEqualTo(2);
            await Assert.That(model.ChatImages[0]).IsSameReferenceAs(first);
            window.SetChatEditorExpanded(true);
            await Assert.That(double.IsPositiveInfinity(box.MaxHeight)).IsTrue();
            box.Text = "Explain this screenshot in detail";
            window.SetChatEditorExpanded(false);
            window.SetChatEditorExpanded(true);
            await Assert.That(model.HasChatImage).IsTrue();
            await Assert.That(model.Prompt).IsEqualTo("Explain this screenshot in detail");
            await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.SentContext).IsEqualTo(scope);
            await Assert.That(chat.SentText).IsEqualTo("Explain this screenshot in detail");
            await Assert.That(chat.SentImages!.Count).IsEqualTo(2);
            await Assert.That(chat.SentImages[0]).IsSameReferenceAs(image);
            await Assert.That(chat.SentImages[1]).IsSameReferenceAs(second);
            await Assert.That(chat.Messages.Count).IsEqualTo(1);
            await Assert.That(model.HasChatImage).IsFalse();
            await Assert.That(model.Prompt).IsEqualTo("");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ChatInputKeepsFailedDraftInItsConversationAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture() { DelayedResult = new(), };
            var speech = new TestDictation() { Denied = true, };
            using var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, dictation: speech);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
            model.Prompt = "Keep this";
            await model.StartDictationCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(model.HasChatDiagnostic).IsTrue();
            await Assert.That(model.IsDictating).IsFalse();
            await Assert.That(model.Prompt).IsEqualTo("Keep this");
            model.AttachChatImage(new ChatImage("image/jpeg", new byte[] { 1, }), new RenderTargetBitmap(new Avalonia.PixelSize(8, 8)));
            model.AttachChatImage(new ChatImage("image/png", new byte[] { 2, }), new RenderTargetBitmap(new Avalonia.PixelSize(8, 8)));
            chat.DelayedResult.SetException(new InvalidOperationException("Image not supported"));
            await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(model.ChatDiagnostic).IsEqualTo("Image not supported");
            speech.Denied = false;
            var recording = model.StartDictationCommand.ExecuteAsync(null);
            model.Browser.SelectedProjectTab = 1;
            Dispatcher.UIThread.RunJobs();
            await recording.ConfigureAwait(true);
            await Assert.That(model.HasChatImage).IsFalse();
            await Assert.That(model.Prompt).IsEqualTo("");
            model.Browser.SelectedProjectTab = 0;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Prompt).IsEqualTo("Keep this");
            await Assert.That(model.ChatImages.Count).IsEqualTo(2);
            model.RemoveChatImageCommand.Execute(model.ChatImages[0]);
            await Assert.That(model.HasChatImage).IsTrue();
            model.RemoveChatImageCommand.Execute(model.ChatImages[0]);
            await Assert.That(model.HasChatImage).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class TestDictation : IChatDictationService
    {
        public bool Denied { get; set; }

        public async Task<string> DictateAsync(Task stop, IProgress<int> audioLevel, CancellationToken cancellationToken)
        {
            if (Denied)
            {
                throw new UnauthorizedAccessException();
            }

            audioLevel.Report(65);
            await stop.WaitAsync(cancellationToken).ConfigureAwait(false);
            return "this screenshot";
        }
    }

    [Test]
    public async Task SwitchingTabsUpdatesChatScopePreservesDraftsAndDoesNotLeakIssueContextAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            await Assert.That(model.ChatScope?.Tab).IsNull();
            await Assert.That(model.ChatEmptyHint).IsEqualTo(Localization.Chat.EmptyHintIssues);
            model.Prompt = "Draft for issues tab";

            model.Browser.SelectedProjectTab = 1;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ChatScope?.Tab).IsEqualTo(ChatTabKind.Tasks);
            await Assert.That(model.ChatScope?.IssueId).IsNull();
            await Assert.That(model.ChatScopeTitle).IsEqualTo(Localization.Chat.TasksChatTitle);
            await Assert.That(model.ChatEmptyHint).IsEqualTo(Localization.Chat.EmptyHintTasks);
            await Assert.That(model.Prompt).IsEqualTo("");
            model.Prompt = "Draft for tasks tab";

            model.Browser.SelectedProjectTab = 2;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ChatScope?.Tab).IsEqualTo(ChatTabKind.Reviews);
            await Assert.That(model.ChatScopeTitle).IsEqualTo(Localization.Chat.ReviewsChatTitle);
            await Assert.That(model.ChatEmptyHint).IsEqualTo(Localization.Chat.EmptyHintReviews);

            model.Browser.SelectedProjectTab = 3;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ChatScope?.Tab).IsEqualTo(ChatTabKind.Settings);
            await Assert.That(model.ChatScopeTitle).IsEqualTo(Localization.Chat.SettingsChatTitle);
            await Assert.That(model.ChatEmptyHint).IsEqualTo(Localization.Chat.EmptyHintSettings);

            model.Browser.SelectedProjectTab = 4;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ChatScope?.Tab).IsEqualTo(ChatTabKind.Setup);
            await Assert.That(model.ChatScopeTitle).IsEqualTo(Localization.Chat.SetupChatTitle);
            await Assert.That(model.ChatEmptyHint).IsEqualTo(Localization.Chat.EmptyHintSetup);

            model.Browser.SelectedProjectTab = 1;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Prompt).IsEqualTo("Draft for tasks tab");

            model.Browser.SelectedProjectTab = 0;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Prompt).IsEqualTo("Draft for issues tab");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task QueuedChatFailureAfterTabSwitchRemovesActivityAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture() { DelayedResult = new(), WaitForCapacity = true, };
            using var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            model.Browser.SelectedProjectTab = 1;
            Dispatcher.UIThread.RunJobs();
            model.Prompt = "Analyze task queue";
            var sendRun = model.SendChatCommand.ExecuteAsync(null);
            await chat.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            model.Browser.SelectedProjectTab = 3;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ActiveAgentWorkItems.Single().IsRunning).IsFalse();
            chat.DelayedResult.SetException(new InvalidOperationException("Chat unavailable"));
            await sendRun.ConfigureAwait(true);
            await Assert.That(model.ActiveAgentWorkItems).IsEmpty();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task InFlightChatSurvivesTabSwitchTracksWaitingAndUnreadAndNavigatesBackAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture() { DelayedResult = new(), WaitForCapacity = true, };
            using var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            model.Browser.SelectedProjectTab = 1;
            Dispatcher.UIThread.RunJobs();
            var tasksScope = model.ChatScope!;
            model.Prompt = "Analyze task queue";
            var sendRun = model.SendChatCommand.ExecuteAsync(null);
            await chat.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            await Assert.That(model.IsCurrentConversationWaiting).IsTrue();
            await Assert.That(model.WaitingChatCount).IsEqualTo(1);
            await Assert.That(model.VisibleChatMessages.Count).IsEqualTo(1);
            await Assert.That(model.VisibleChatMessages[0].IsOwner).IsTrue();
            await Assert.That(model.VisibleChatMessages[0].IsPendingOptimistic).IsTrue();

            model.Browser.SelectedProjectTab = 3;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.IsCurrentConversationWaiting).IsFalse();
            await Assert.That(model.WaitingChatCount).IsEqualTo(1);
            await Assert.That(model.ActiveAgentWorkItems.Count).IsEqualTo(1);
            await Assert.That(model.ActiveAgentWorkItems[0].IsRunning).IsFalse();
            await Assert.That(model.ActiveAgentWorkItems[0].CanCancel).IsTrue();

            chat.DelayedResult.SetResult(new(
                tasksScope,
                [
                    new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Analyze task queue"),
                    new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Tasks are ready."),
                ],
                [],
                [],
                false));
            await sendRun.ConfigureAwait(true);

            await Assert.That(model.WaitingChatCount).IsEqualTo(0);
            await Assert.That(model.HasUnreadChatReplies).IsTrue();
            await Assert.That(model.UnreadChatReplyCount).IsEqualTo(1);
            await Assert.That(model.ActiveChatSessions.Any(item => item.HasUnreadReply)).IsTrue();

            var unreadSession = model.ActiveChatSessions.First(item => item.HasUnreadReply);
            await model.OpenActiveChatSessionCommand.ExecuteAsync(unreadSession).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Browser.SelectedProjectTab).IsEqualTo(1);
            await Assert.That(model.HasUnreadChatReplies).IsFalse();

            model.Browser.SelectedProjectTab = 0;
            Dispatcher.UIThread.RunJobs();
            model.MarkChatScopeUnread(tasksScope);
            await Assert.That(model.HasUnreadChatReplies).IsTrue();
            model.MarkAllChatsReadCommand.Execute(null);
            await Assert.That(model.HasUnreadChatReplies).IsFalse();
            await model.Browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StructuredChatQuestionCardSupportsRecommendedMultiSelectAndOtherAnswerAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            var scope = model.ChatScope!;

            var questions = new ChatQuestion[]
            {
                new("q1", "Pick target scope", [
                    new("Current branch", "Use default branch", IsRecommended: true),
                    new("Feature branch", "Use feature branch"),
                ]),
                new("q2", "Select checks", [
                    new("Unit tests"),
                    new("Formatting"),
                ], AllowMultiple: true),
                new("q3", "Push after checks?", [
                    new("Yes, push now", IsRecommended: true),
                    new("Hold locally"),
                ]),
            };
            chat.Decision = new(Guid.NewGuid(), 1, scope, ChatDecisionKind.PublishIssue, ChatDecisionState.Pending,
                "Draft", "Body");
            chat.Messages =
            [
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Help configure"),
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Please confirm options.", "run-9", questions),
            ];

            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            await Assert.That(model.ActiveChatQuestionCard).IsNotNull();
            await Assert.That(model.VisibleChatMessages[^1].HasQuestionChin).IsTrue();
            var card = model.ActiveChatQuestionCard!;
            await Assert.That(card.HasMultipleQuestions).IsTrue();
            await Assert.That(card.PageLabel).IsEqualTo("1 / 3");
            await Assert.That(card.CanGoPrevious).IsFalse();
            await Assert.That(card.CanGoNext).IsTrue();
            await Assert.That(model.ShowRetryPreparationAction).IsFalse();
            await Assert.That(card.Questions[0].Choices.Count).IsEqualTo(2);
            await Assert.That(card.Questions[0].AllowCustomAnswer).IsTrue();
            await Assert.That(card.CanSubmit).IsFalse();
            await Assert.That(card.ShowNextActionButton).IsFalse();
            await Assert.That(card.ShowSubmitActionButton).IsTrue();

            card.Questions[0].ToggleChoiceCommand.Execute(card.Questions[0].Choices[0]);
            await Assert.That(card.Questions[0].Choices[0].IsSelected).IsTrue();
            await Assert.That(card.AnsweredCount).IsEqualTo(1);
            await Assert.That(card.CanSubmit).IsFalse();
            await Assert.That(card.PageLabel).IsEqualTo("2 / 3");

            card.PreviousQuestionCommand.Execute(null);
            await Assert.That(card.PageLabel).IsEqualTo("1 / 3");
            await Assert.That(card.ShowNextActionButton).IsTrue();
            await Assert.That(card.ShowSubmitActionButton).IsFalse();
            card.Questions[0].CustomAnswer = "Custom branch";
            await Assert.That(card.Questions[0].Choices[0].IsSelected).IsFalse();
            await Assert.That(card.PageLabel).IsEqualTo("1 / 3");
            card.Questions[0].ToggleChoiceCommand.Execute(card.Questions[0].Choices[0]);
            await Assert.That(card.Questions[0].CustomAnswer).IsEqualTo("");
            await Assert.That(card.PageLabel).IsEqualTo("2 / 3");
            await Assert.That(card.CanGoPrevious).IsTrue();

            card.Questions[1].ToggleChoiceCommand.Execute(card.Questions[1].Choices[0]);
            card.Questions[1].CustomAnswer = "Native AOT";
            await Assert.That(card.PageLabel).IsEqualTo("2 / 3");
            await Assert.That(card.AnsweredCount).IsEqualTo(2);
            await Assert.That(card.CanSubmit).IsFalse();
            await Assert.That(card.ShowNextActionButton).IsTrue();

            card.NextUnansweredQuestionCommand.Execute(null);
            await Assert.That(card.PageLabel).IsEqualTo("3 / 3");
            await Assert.That(card.CanGoNext).IsFalse();
            card.Questions[2].ToggleChoiceCommand.Execute(card.Questions[2].Choices[0]);
            await Assert.That(card.AnsweredCount).IsEqualTo(3);
            await Assert.That(card.CanSubmit).IsTrue();
            await Assert.That(card.PageLabel).IsEqualTo("3 / 3");
            await Assert.That(card.ShowNextActionButton).IsFalse();
            await Assert.That(card.ShowSubmitActionButton).IsTrue();

            var cardView = new ChatQuestionCard() { DataContext = card, };
            await Assert.That(cardView.FindControl<Button>("SubmitChatQuestionsButton")).IsNotNull();
            await Assert.That(cardView.FindControl<Button>("NextUnansweredQuestionButton")).IsNotNull();
            await Assert.That(cardView.FindControl<Button>("PreviousQuestionButton")).IsNotNull();
            await Assert.That(cardView.FindControl<Button>("NextQuestionButton")).IsNotNull();

            var answer = card.BuildAnswerText();
            await Assert.That(answer).Contains("Current branch");
            await Assert.That(answer).Contains("Unit tests, Native AOT");
            await Assert.That(answer).Contains("Yes, push now");

            var ownerReplyItem = ChatMessageItem.FromMessage(new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", answer));
            await Assert.That(ownerReplyItem.HasStructuredAnswers).IsTrue();
            await Assert.That(ownerReplyItem.Answers.Count).IsEqualTo(3);
            await Assert.That(ownerReplyItem.Answers[0].ShowDivider).IsFalse();
            await Assert.That(ownerReplyItem.Answers[1].ShowDivider).IsTrue();
            await Assert.That(ownerReplyItem.Answers[2].ShowDivider).IsTrue();
            await Assert.That(ownerReplyItem.Answers[0].Answer).IsEqualTo("Current branch");
            await Assert.That(ownerReplyItem.Answers[1].Answer).IsEqualTo("Unit tests, Native AOT");
            await Assert.That(ownerReplyItem.Answers[2].Answer).IsEqualTo("Yes, push now");

            chat.DelayedResult = new();
            var submitRun = model.SubmitChatQuestionsCommand.ExecuteAsync(null);
            await chat.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            await Assert.That(model.ActiveChatQuestionCard).IsNull();
            await Assert.That(model.VisibleChatMessages.All(item => !item.HasQuestionChin)).IsTrue();
            chat.DelayedResult.SetResult(new(scope, chat.Messages, [chat.Decision,], [chat.Decision,], false));
            await submitRun.ConfigureAwait(true);
            await Assert.That(chat.SentContext).IsEqualTo(scope);
            await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.Discuss);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ActionEventStripIsCollapsedByDefaultAndExpandsDetailsOnDemandAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            var scope = model.ChatScope!;

            var actionEvent = new ChatActionEvent(
                ChatEventKind.Info,
                "Updated Settings",
                "#73",
                new Uri("https://github.com/TedToolkit/DevAgents/issues/73"),
                Details:
                [
                    new("AgentRole.Chat", "Gemini", "Codex"),
                ]);
            chat.Decision = new(Guid.NewGuid(), 1, scope, ChatDecisionKind.PublishIssue, ChatDecisionState.Pending,
                "Draft", "Body");
            chat.Messages =
            [
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Harness", actionEvent.Summary, ActionEvent: actionEvent),
            ];

            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            await Assert.That(model.VisibleChatMessages.Count).IsEqualTo(1);
            await Assert.That(model.VisibleChatMessages[0].IsActionEvent).IsTrue();
            var card = (ChatActionEventViewModel)model.VisibleChatMessages[0].ActionEventCard!;
            await Assert.That(card.IsExpanded).IsFalse();
            await Assert.That(card.HasTarget).IsTrue();
            await Assert.That(card.HasDetails).IsTrue();

            card.ToggleExpandedCommand.Execute(null);
            await Assert.That(card.IsExpanded).IsTrue();

            var rowView = new ChatActionEventRow() { DataContext = card, };
            await Assert.That(rowView.FindControl<Button>("ActionTargetPillButton")).IsNotNull();
            await Assert.That(rowView.FindControl<Button>("ToggleActionDetailsButton")).IsNotNull();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StoppingInFlightChatShowsContinueBannerAndResumesCleanlyAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture() { DelayedResult = new(), };
            var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            var scope = model.ChatScope!;

            model.Prompt = "Summarize open blockers";
            var sendRun = model.SendChatCommand.ExecuteAsync(null);
            await chat.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

            await Assert.That(model.IsSendingChat).IsTrue();
            await Assert.That(model.HasStoppedChatTurn).IsFalse();

            model.CancelInteractiveChatCommand.Execute(null);
            chat.DelayedResult.TrySetCanceled();
            await sendRun.ConfigureAwait(true);

            await Assert.That(model.IsSendingChat).IsFalse();
            await Assert.That(model.HasStoppedChatTurn).IsTrue();
            await Assert.That(model.ChatDiagnostic).IsEqualTo("");

            model.Browser.SelectedProjectTab = 1;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.HasStoppedChatTurn).IsFalse();

            model.Browser.SelectedProjectTab = 0;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.HasStoppedChatTurn).IsTrue();

            chat.DelayedResult = new();
            var continueRun = model.ContinueChatCommand.ExecuteAsync(null);
            await Assert.That(model.HasStoppedChatTurn).IsFalse();
            chat.DelayedResult.SetResult(new(
                scope,
                [
                    new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Summarize open blockers"),
                    new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Resumed and completed."),
                ],
                [],
                [],
                false));
            await continueRun.ConfigureAwait(true);

            await Assert.That(model.HasStoppedChatTurn).IsFalse();
            await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.Discuss);

            chat.DelayedResult = new();
            model.Prompt = "Second question";
            var secondRun = model.SendChatCommand.ExecuteAsync(null);
            await chat.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            model.CancelInteractiveChatCommand.Execute(null);
            chat.DelayedResult.TrySetCanceled();
            await secondRun.ConfigureAwait(true);
            await Assert.That(model.HasStoppedChatTurn).IsTrue();

            model.DismissStoppedChatCommand.Execute(null);
            await Assert.That(model.HasStoppedChatTurn).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ChatModesUpdatePerScopePersistPerConversationAndSupportZeroTypingAndSlashPickerAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            using var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new ChatModeRegistry());
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            await Assert.That(model.ShowChatSessionLauncher).IsTrue();
            await Assert.That(model.IsChatSessionActive).IsFalse();
            await Assert.That(model.AvailableChatModes.Select(item => item.Id).ToArray())
                .IsEquivalentTo(
                [
                    ChatModeId.RecentDigest,
                    ChatModeId.BacklogTriage,
                    ChatModeId.Ask,
                    ChatModeId.DraftIssue,
                    ChatModeId.AuditBranch,
                ]);
            await Assert.That(model.AvailableChatModes.All(item => !string.IsNullOrWhiteSpace(item.TrailingIconTooltip))).IsTrue();
            await Assert.That(model.CanSendChat).IsFalse();

            var presetItem = DevAgents.Desktop.Models.ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Triage", ModeId: ChatModeId.BacklogTriage, IsPresetTrigger: true),
                presetTriggerText: "Backlog Triage");
            await Assert.That(presetItem.IsPresetTrigger).IsTrue();
            await Assert.That(presetItem.IsOwner).IsFalse();
            await Assert.That(presetItem.PresetTriggerLabel).IsEqualTo("Backlog Triage");

            var agentItem = DevAgents.Desktop.Models.ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Done", Runtime: RuntimeKind.Codex,
                    ModelId: "gpt-5.4", ReasoningEffort: "medium", TokenUsage: new(1000, 200, TotalTokens: 1200)));
            await Assert.That(agentItem.HasRuntime).IsTrue();
            await Assert.That(agentItem.ModelDisplayText).IsEqualTo("gpt-5.4 · medium");
            await Assert.That(agentItem.HasTokens).IsTrue();
            await Assert.That(agentItem.TokenText).IsEqualTo("1.2k");

            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.RecentDigest).ConfigureAwait(true);
            await Assert.That(model.IsChatSessionActive).IsTrue();
            await Assert.That(model.SelectedChatMode?.Id).IsEqualTo(ChatModeId.RecentDigest);
            await Assert.That(chat.SentMode).IsEqualTo(ChatModeId.RecentDigest);
            await Assert.That(chat.Messages.Count).IsEqualTo(1);

            model.Browser.SelectedProjectTab = 4;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ShowChatSessionLauncher).IsTrue();
            await Assert.That(model.AvailableChatModes.Select(item => item.Id).ToArray())
                .IsEquivalentTo([ChatModeId.AuditSetup, ChatModeId.Ask,]);

            model.Browser.SelectedProjectTab = 0;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.IsChatSessionActive).IsTrue();
            await Assert.That(model.SelectedChatMode?.Id).IsEqualTo(ChatModeId.RecentDigest);

            model.ApplySuggestedModeSwitchCommand.Execute(
                new ChatModeSwitchSuggestion(ChatModeId.DraftIssue, "Ready to draft", "Draft an issue for CI"));
            await Assert.That(model.SelectedChatMode?.Id).IsEqualTo(ChatModeId.DraftIssue);
            await Assert.That(model.Prompt).IsEqualTo("Draft an issue for CI");

            await model.CloseChatSessionCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(model.IsChatSessionActive).IsFalse();
            await Assert.That(model.ShowChatSessionLauncher).IsTrue();
            await Assert.That(model.Prompt).IsEqualTo("");
            await model.Browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task PendingDecisionBlocksFinishAndSingleModeEmptySessionHidesCloseButtonAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new ChatModeRegistry());
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            var scope = model.ChatScope!;
            chat.Decision = new(
                Guid.NewGuid(),
                1,
                scope,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Pending,
                "Draft issue",
                "Body");
            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            await Assert.That(model.HasPendingChatDecisions).IsTrue();
            await Assert.That(model.IsChatSessionActive).IsTrue();
            await Assert.That(model.CanCloseChatSession).IsFalse();
            await Assert.That(model.CloseChatSessionDisabledReason)
                .IsEqualTo(DevAgents.Desktop.Localization.Disabled.ChatPendingDecisions);

            chat.Decision = new(
                Guid.NewGuid(),
                1,
                scope,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Failed,
                "Failed issue",
                "Body");
            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);

            await Assert.That(model.HasPendingChatDecisions).IsTrue();
            await Assert.That(model.IsChatSessionActive).IsTrue();
            await Assert.That(model.CanCloseChatSession).IsFalse();

            var singleModeChat = new DesktopChatFixture();
            var singleModeModel = new WorkspaceViewModel(
                singleModeChat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new SingleModeRegistry());
            await singleModeModel.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            singleModeModel.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            singleModeChat.Decision = new(
                Guid.NewGuid(),
                1,
                singleModeModel.ChatScope!,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Completed,
                "Scope",
                "Body");

            await Assert.That(singleModeModel.AvailableChatModes.Count).IsEqualTo(1);
            await Assert.That(singleModeModel.IsChatSessionActive).IsTrue();
            await Assert.That(singleModeModel.ShowCloseChatSessionButton).IsFalse();
            await Assert.That(singleModeModel.CanCloseChatSession).IsFalse();

            singleModeModel.Prompt = "Hello";
            await singleModeModel.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(singleModeModel.ShowCloseChatSessionButton).IsTrue();
            await Assert.That(singleModeModel.CanCloseChatSession).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task AuditBranchModeOpensSelectorAndForwardsTargetBranchAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            using var viewModel = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new DevAgents.Application.Chat.ChatModeRegistry());
            await viewModel.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            viewModel.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            await viewModel.StartChatSessionCommand.ExecuteAsync(ChatModeId.AuditBranch).ConfigureAwait(true);
            await Assert.That(chat.SentMode).IsNull();
            await Assert.That(viewModel.IsChatSessionActive).IsTrue();
            await Assert.That(viewModel.ShowAuditBranchSelector).IsTrue();
            await Assert.That(viewModel.CanSendChat).IsTrue();

            viewModel.SelectedAuditBranch = "release/2.0";
            await viewModel.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.SentMode).IsEqualTo(ChatModeId.AuditBranch);
            await Assert.That(chat.SentTargetBranch).IsEqualTo("release/2.0");

            await viewModel.StartChatSessionCommand.ExecuteAsync(ChatModeId.DraftIssue).ConfigureAwait(true);
            await Assert.That(viewModel.ShowAuditBranchSelector).IsTrue();
            viewModel.SelectedAuditBranch = "release/2.0";
            viewModel.Prompt = "Draft an Issue on release/2.0";
            await viewModel.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.SentMode).IsEqualTo(ChatModeId.DraftIssue);
            await Assert.That(chat.SentTargetBranch).IsEqualTo("release/2.0");

            var project = fixture.Service.State.Projects.Single().Registration;
            var context = new ChatContext(project.ProjectStateId, project.Identity, Tab: ChatTabKind.Issues);
            var publishedDecision = new ChatDecision(
                Guid.NewGuid(),
                1,
                context,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Completed,
                "Published item",
                "Body",
                Issue: new NativeIssue(
                    42,
                    42,
                    "Published item",
                    "Body",
                    new Uri("https://github.com/owner/repo/issues/42"),
                    "open",
                    null,
                    [],
                    [],
                    null,
                    DateTimeOffset.UtcNow,
                    new NativeAccount(1, "octocat")),
                Labels: ["bug",],
                Milestone: "v1.0");
            var item = new DevAgents.Desktop.Models.ChatDecisionItem(publishedDecision, "owner/repo");
            await Assert.That(item.HasIssue).IsTrue();
            await Assert.That(item.OpenIssueLabel).IsEqualTo(DevAgents.Desktop.Localization.Issues.OpenOnGitHub);
            await Assert.That(item.HasLabels).IsTrue();
            await Assert.That(item.HasMilestone).IsTrue();
            await Assert.That(item.Milestone).IsEqualTo("v1.0");

            var gitlabContext = new ChatContext(
                Guid.NewGuid(),
                new(RepositoryPlatform.GitLab, new Uri("https://gitlab.com/api/v4"), 200),
                Tab: ChatTabKind.Issues);
            var gitlabDecisionItem = new DevAgents.Desktop.Models.ChatDecisionItem(
                publishedDecision with { Context = gitlabContext, },
                "group/repo");
            await Assert.That(gitlabDecisionItem.OpenIssueLabel).IsEqualTo(DevAgents.Desktop.Localization.Issues.OpenOnGitLab);

            var pendingSession = new DevAgents.Desktop.Models.ActiveChatSessionItem(
                context,
                "Project Chat",
                "DevAgents",
                "Pending",
                "5m ago",
                "Branch Technical Audit",
                Material.Icons.MaterialIconKind.FolderOutline,
                HasPendingDecision: true,
                IsLiveBusy: false,
                HasUnreadReply: false);
            await Assert.That(pendingSession.ShowPendingDot).IsTrue();
            await Assert.That(pendingSession.ToolTipText).IsEqualTo("Pending · Branch Technical Audit");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ThinkingAvatarReflectsResolvedChatRuntimeDuringInFlightRequestAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration;
        var projectScope = new WorkspaceSettingsScope(
            fixture.Root,
            ProjectStateId: project.ProjectStateId,
            ProjectIdentity: project.Identity);
        await fixture.Service.UpdateScopeSettingsAsync(
            projectScope,
            new WorkspaceScopeOverrides(
                AgentAssignments:
                [
                    new AgentRoleAssignment(AgentRole.Chat, Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),
                ]),
            CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            chat.DelayedResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using var viewModel = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new ChatModeRegistry());
            await viewModel.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            viewModel.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            viewModel.Prompt = "Check architecture";
            var sendTask = viewModel.SendChatCommand.ExecuteAsync(null);
            await chat.Started.Task.ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(50).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();

            await Assert.That(viewModel.IsCurrentConversationWaiting).IsTrue();
            await Assert.That(viewModel.HasWaitingChatRuntime).IsTrue();
            await Assert.That(viewModel.ShowWaitingChatFallbackRobot).IsFalse();
            await Assert.That(viewModel.WaitingChatRuntime).IsEqualTo(RuntimeKind.Gemini);

            chat.DelayedResult.TrySetResult(new ChatSnapshot(viewModel.ChatScope!, [], [], [], false));
            await sendTask.ConfigureAwait(true);
            await Assert.That(viewModel.IsCurrentConversationWaiting).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task LongMessageCollapsesOpensReaderDialogAndRestoresModeBadgeAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var shortAgent = DevAgents.Desktop.Models.ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Short reply."));
            await Assert.That(shortAgent.IsLongMessage).IsFalse();
            await Assert.That(double.IsPositiveInfinity(shortAgent.BodyMaxHeight)).IsTrue();

            var longMarkdown = string.Join('\n', Enumerable.Range(1, 14).Select(i => $"- Finding {i}: evidence line"));
            var longAgent = DevAgents.Desktop.Models.ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", longMarkdown, Runtime: RuntimeKind.Codex, ModelId: "gpt-5.4"));
            await Assert.That(longAgent.IsLongMessage).IsTrue();
            await Assert.That(longAgent.BodyMaxHeight).IsEqualTo(220d);

            var longOwner = DevAgents.Desktop.Models.ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", longMarkdown));
            await Assert.That(longOwner.IsLongMessage).IsFalse();

            var msgDialog = new DevAgents.Desktop.Views.ChatMessageReaderDialog(longAgent);
            await Assert.That(double.IsNaN(msgDialog.Width)).IsTrue();
            await Assert.That(double.IsPositiveInfinity(msgDialog.MaxHeight)).IsTrue();

            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            using var viewModel = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new ChatModeRegistry());
            await viewModel.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            viewModel.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            var scope = viewModel.ChatScope!;
            chat.Messages =
            [
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Audit", ModeId: ChatModeId.AuditBranch, IsPresetTrigger: true),
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", longMarkdown, ModeId: ChatModeId.AuditBranch),
            ];
            chat.Decision = new(
                Guid.NewGuid(),
                1,
                scope,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Pending,
                "Audit finding",
                longMarkdown);

            await viewModel.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(viewModel.SelectedChatMode?.Id).IsEqualTo(ChatModeId.AuditBranch);
            await Assert.That(viewModel.ShowAuditBranchSelector).IsTrue();
            await Assert.That(viewModel.ChatDecisions.Count).IsEqualTo(1);

            var decisionDialog = new DevAgents.Desktop.Views.ChatMessageReaderDialog(viewModel.ChatDecisions[0]);
            await Assert.That(double.IsNaN(decisionDialog.Width)).IsTrue();
            await Assert.That(double.IsPositiveInfinity(decisionDialog.MaxHeight)).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RefreshReturningEmptySnapshotAutoFinishesPopulatedSessionToLauncherAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            using var viewModel = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance,
                chatModes: new ChatModeRegistry());
            await viewModel.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            viewModel.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);

            await viewModel.StartChatSessionCommand.ExecuteAsync(ChatModeId.AuditBranch).ConfigureAwait(true);
            await Assert.That(viewModel.IsChatSessionActive).IsTrue();
            await Assert.That(viewModel.ShowChatSessionLauncher).IsFalse();

            // Untouched empty session stays active across refresh.
            await viewModel.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(viewModel.IsChatSessionActive).IsTrue();
            await Assert.That(viewModel.ShowChatSessionLauncher).IsFalse();

            // Populate session, then simulate backend auto-finish returning empty messages.
            chat.Decision = new(
                Guid.NewGuid(),
                1,
                viewModel.ChatScope!,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Completed,
                "Done",
                "Body");
            chat.Messages =
            [
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Audit", ModeId: ChatModeId.AuditBranch, IsPresetTrigger: true),
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Done", ModeId: ChatModeId.AuditBranch),
            ];
            await viewModel.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(viewModel.ChatMessages.Count).IsEqualTo(2);

            chat.Messages = [];
            await viewModel.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(viewModel.ChatMessages.Count).IsEqualTo(0);
            await Assert.That(viewModel.IsChatSessionActive).IsFalse();
            await Assert.That(viewModel.ShowChatSessionLauncher).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class SingleModeRegistry : IChatModeRegistry
    {
        private static readonly ChatModeDefinition _ask = new(
            ChatModeId.Ask,
            ChatModeInputRequirement.Required,
            ChatModeExecutionKind.AiConversational,
            IsDefault: true,
            ShowAsQuickPreset: false);

        public IReadOnlyList<ChatModeDefinition> GetModes(ChatContext context)
        {
            return [_ask,];
        }

        public IReadOnlyList<ChatModeDefinition> GetAggregateModes(AggregateChatScope scope)
        {
            return [_ask,];
        }

        public ChatModeDefinition ResolveDefault(ChatContext context)
        {
            return _ask;
        }

        public ChatModeDefinition ResolveDefault(AggregateChatScope scope)
        {
            return _ask;
        }

        public ChatModeDefinition? Find(ChatModeId id)
        {
            return id == ChatModeId.Ask ? _ask : null;
        }

        public bool IsAllowed(ChatContext context, ChatModeId mode)
        {
            return mode == ChatModeId.Ask;
        }

        public bool IsAllowed(AggregateChatScope scope, ChatModeId mode)
        {
            return mode == ChatModeId.Ask;
        }
    }

    [Test]
    public async Task LongMessageWithQuestionCollapsesInlineChinAndThinkingShowsModelMetadataAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(
                chat,
                runtime,
                fixture.Service,
                appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            var scope = model.ChatScope!;

            chat.DelayedResult = new();
            model.Prompt = "Check thinking metadata";
            var sendTask = model.SendChatCommand.ExecuteAsync(null);
            await chat.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            await Assert.That(model.IsCurrentConversationWaiting).IsTrue();
            await Assert.That(model.HasWaitingChatRuntime).IsTrue();
            await Assert.That(model.HasWaitingChatModelDisplay).IsTrue();
            await Assert.That(model.WaitingChatHoverMetaLabel).IsNotEmpty();
            chat.DelayedResult.SetResult(new(scope, chat.Messages, [], [], false));
            await sendTask.ConfigureAwait(true);

            var singleQuestion = new ChatQuestion(
                "Findings",
                "Which findings should become Issues?",
                [new("A1: Fix bug", "Fix bug"), new("A2: Add test", "Add test"),],
                AllowMultiple: true);
            var singleCard = new ChatQuestionCardViewModel(Guid.NewGuid(), [singleQuestion,], isPreparationClarification: false);
            singleCard.Questions[0].ToggleChoiceCommand.Execute(singleCard.Questions[0].Choices[0]);
            var singleAnswerText = singleCard.BuildAnswerText();
            await Assert.That(singleAnswerText).StartsWith("- Which findings should become Issues?: ");
            var singleOwnerItem = ChatMessageItem.FromMessage(new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", singleAnswerText));
            await Assert.That(singleOwnerItem.HasStructuredAnswers).IsTrue();
            await Assert.That(singleOwnerItem.Answers.Count).IsEqualTo(1);

            var shortWithQuestion = ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Pick one:", Questions: [singleQuestion,]),
                questionChin: singleCard);
            await Assert.That(shortWithQuestion.IsLongMessage).IsFalse();
            await Assert.That(shortWithQuestion.ShowExpandBar).IsTrue();
            await Assert.That(shortWithQuestion.HasPendingQuestion).IsTrue();
            await Assert.That(shortWithQuestion.ShowQuestionStatusBadge).IsTrue();
            await Assert.That(shortWithQuestion.ExpandButtonText).IsEqualTo(Localization.Chat.ExpandAndAnswer);

            var longMarkdown = new string('x', 520);
            var longWithQuestion = ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", longMarkdown, Questions: [singleQuestion,]),
                questionChin: singleCard);
            await Assert.That(longWithQuestion.IsLongMessage).IsTrue();
            await Assert.That(longWithQuestion.ShowExpandBar).IsTrue();
            await Assert.That(longWithQuestion.HasPendingQuestion).IsTrue();
            await Assert.That(longWithQuestion.ShowQuestionStatusBadge).IsTrue();
            await Assert.That(longWithQuestion.ExpandButtonText).IsEqualTo(Localization.Chat.ExpandAndAnswer);

            var answeredLongMessage = ChatMessageItem.FromMessage(
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", longMarkdown, Questions: [singleQuestion,]),
                questionChin: null,
                answeredItems: singleOwnerItem.Answers);
            await Assert.That(answeredLongMessage.IsAnsweredQuestion).IsTrue();
            await Assert.That(answeredLongMessage.HasAnsweredReply).IsTrue();
            await Assert.That(answeredLongMessage.ExpandButtonText).IsEqualTo(Localization.Chat.ExpandMessage);

            var answeredDialog = new ChatMessageReaderDialog(answeredLongMessage);
            await Assert.That(answeredDialog.FindControl<Border>("StatusBadge")!.IsVisible).IsTrue();
            var answeredHost = answeredDialog.FindControl<Border>("AnsweredSummaryHost")!;
            await Assert.That(answeredHost.IsVisible).IsTrue();
            await Assert.That(answeredHost.Child is ScrollViewer).IsFalse();
            await Assert.That(answeredDialog.FindControl<ItemsControl>("AnsweredItemsList")!.IsVisible).IsTrue();

            var pendingDialog = new ChatMessageReaderDialog(longWithQuestion);
            var questionHost = pendingDialog.FindControl<Border>("QuestionCardHost")!;
            await Assert.That(questionHost.IsVisible).IsTrue();
            await Assert.That(questionHost.Child is ScrollViewer).IsFalse();

            var pendingDecision = new ChatDecisionItem(
                new ChatDecision(
                    Guid.NewGuid(),
                    1,
                    scope,
                    ChatDecisionKind.PublishIssue,
                    ChatDecisionState.Pending,
                    "Title",
                    new string('d', 400)),
                "owner/repo");
            await Assert.That(pendingDecision.IsLongBody).IsTrue();
            await Assert.That(pendingDecision.BodyMaxHeight).IsEqualTo(150);
            await Assert.That(pendingDecision.ExpandButtonText).IsEqualTo(Localization.Chat.ExpandAndAnswer);
            await Assert.That(pendingDecision.ExpandBadgeText).IsEqualTo(Localization.Chat.QuestionPendingBadge);

            var completedDecision = new ChatDecisionItem(
                pendingDecision.Decision with { State = ChatDecisionState.Completed, },
                "owner/repo");
            await Assert.That(completedDecision.ExpandButtonText).IsEqualTo(Localization.Chat.ExpandMessage);
            await Assert.That(completedDecision.ExpandBadgeText).IsEqualTo(completedDecision.Status);
            await Assert.That(completedDecision.DecidedSummaryText).IsEqualTo(completedDecision.Status);

            var decidedDialog = new ChatMessageReaderDialog(completedDecision);
            await Assert.That(decidedDialog.FindControl<Border>("StatusBadge")!.IsVisible).IsTrue();
            await Assert.That(decidedDialog.FindControl<Border>("AnsweredSummaryHost")!.IsVisible).IsTrue();
            await Assert.That(decidedDialog.FindControl<Border>("DecisionActionBar")!.IsVisible).IsFalse();

            chat.DelayedResult = null;
            chat.Decision = completedDecision.Decision;
            chat.Messages = [new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Please pick:", Questions: [singleQuestion,]),];
            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(model.HasPendingChatInteraction).IsTrue();
            await Assert.That(model.CanTypeChatInput).IsFalse();
            await Assert.That(model.CanSendChat).IsFalse();
            await Assert.That(model.ActiveChatPromptPlaceholder).IsEqualTo(Localization.Chat.PendingInteractionPlaceholder);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}