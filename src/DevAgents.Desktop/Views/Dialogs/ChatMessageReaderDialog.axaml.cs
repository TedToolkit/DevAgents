// -----------------------------------------------------------------------
// <copyright file="ChatMessageReaderDialog.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.Views;

internal sealed partial class ChatMessageReaderDialog : UserControl
{
    private readonly string _rawMarkdown = "";

    public ChatMessageReaderDialog()
    {
        InitializeComponent();
    }

    public ChatMessageReaderDialog(ChatMessageItem item, Func<Task>? onSubmitQuestions = null)
        : this()
    {
        ArgumentNullException.ThrowIfNull(item);
        _rawMarkdown = item.Text;
        HeaderTitle.Text = item.DisplayAuthor;
        HeaderSubtitle.Text = item.HasModelDisplay
            ? $"{item.ModelDisplayText} · {item.TimestampLabel}"
            : item.TimestampLabel;
        HeaderSubtitle.IsVisible = !string.IsNullOrWhiteSpace(HeaderSubtitle.Text);
        ReaderMarkdownView.Markdown = _rawMarkdown;

        if (item.IsAnsweredQuestion)
        {
            ShowAnsweredMessageSummary(item);
        }

        if (item.QuestionChin is { } questionCard)
        {
            ReaderQuestionCard.DataContext = questionCard;
            if (onSubmitQuestions is not null)
            {
                ReaderQuestionCard.SubmitCommand = new AsyncRelayCommand(async () =>
                {
                    CloseRequested?.Invoke(this, EventArgs.Empty);
                    await onSubmitQuestions().ConfigureAwait(true);
                });
            }

            QuestionCardHost.IsVisible = true;
        }

        if (item.HasRuntime)
        {
            BrandLogo.Runtime = item.Runtime;
            BrandLogo.IsVisible = true;
            FallbackIcon.IsVisible = false;
        }
        else if (item.IsDeterministicHarnessCard)
        {
            HarnessIcon.IsVisible = true;
            FallbackIcon.IsVisible = false;
        }
    }

    public ChatMessageReaderDialog(
        ChatDecisionItem item,
        Func<Task>? onApprove = null,
        Func<Task>? onReject = null,
        Action? onRevise = null,
        bool isBusy = false)
        : this()
    {
        ArgumentNullException.ThrowIfNull(item);
        _rawMarkdown = item.Decision.Markdown;
        HeaderTitle.Text = item.Decision.Title;
        HeaderSubtitle.Text = item.HasMilestone
            ? $"{item.Status} · {item.Version} · {item.Milestone} · {item.Destination}"
            : $"{item.Status} · {item.Version} · {item.Destination}";
        if (item.HasLabels)
        {
            DecisionLabelsList.ItemsSource = item.Labels;
            DecisionLabelsList.IsVisible = true;
        }

        ReaderMarkdownView.Markdown = _rawMarkdown;

        DecisionIcon.IsVisible = true;
        FallbackIcon.IsVisible = false;

        if (item.CanDecide)
        {
            ConfigureDecisionActions(onApprove, onReject, onRevise, isBusy);
            return;
        }

        StatusBadgeLabel.Text = item.Status;
        StatusBadge.IsVisible = true;
        AnsweredSummaryTitle.Text = Localization.Chat.YourDecision;
        AnsweredFallbackText.Text = item.DecidedSummaryText;
        AnsweredFallbackText.IsVisible = !string.IsNullOrWhiteSpace(item.DecidedSummaryText);
        AnsweredSummaryHost.IsVisible = true;
    }

    public event EventHandler? CloseRequested;

    public void ConfigureForHostSize(double hostWidth, double hostHeight)
    {
        if (hostWidth > 0)
        {
            Width = Math.Clamp(hostWidth - 96, 480, 880);
        }

        if (hostHeight <= 0)
        {
            return;
        }

        MaxHeight = Math.Clamp(hostHeight - 96, 360, 760);
    }

    private void DialogKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape)
        {
            return;
        }

        args.Handled = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void CopyClicked(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(_rawMarkdown).ConfigureAwait(true);
        CopyIcon.Kind = MaterialIconKind.Check;
        CopyLabel.Text = Localization.Chat.CopiedMessage;
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ShowAnsweredMessageSummary(ChatMessageItem item)
    {
        StatusBadgeLabel.Text = Localization.Chat.QuestionAnsweredBadge;
        StatusBadge.IsVisible = true;
        if (!item.HasAnsweredReply)
        {
            return;
        }

        AnsweredSummaryTitle.Text = Localization.Chat.YourAnswer;
        if (item.AnsweredItems is { Count: > 0, } answeredItems)
        {
            AnsweredItemsList.ItemsSource = answeredItems;
            AnsweredItemsList.IsVisible = true;
        }
        else if (!string.IsNullOrWhiteSpace(item.AnsweredText))
        {
            AnsweredFallbackText.Text = item.AnsweredText;
            AnsweredFallbackText.IsVisible = true;
        }

        AnsweredSummaryHost.IsVisible = true;
    }

    private void ConfigureDecisionActions(
        Func<Task>? onApprove,
        Func<Task>? onReject,
        Action? onRevise,
        bool isBusy)
    {
        ApproveButton.Command = CreateCloseAndInvokeCommand(onApprove);
        RejectButton.Command = CreateCloseAndInvokeCommand(onReject);
        ReviseButton.Command = new RelayCommand(() =>
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            onRevise?.Invoke();
        });
        DecisionActionBar.IsEnabled = !isBusy;
        DecisionActionBar.IsVisible = true;
    }

    private AsyncRelayCommand CreateCloseAndInvokeCommand(Func<Task>? callback)
    {
        return new(async () =>
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            await (callback?.Invoke() ?? Task.CompletedTask).ConfigureAwait(true);
        });
    }
}