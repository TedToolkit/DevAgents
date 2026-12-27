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

    private readonly Action? _onApprove;

    private readonly Action? _onReject;

    private readonly Action? _onRevise;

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
        AnsweredQuestionBadge.IsVisible = item.IsAnsweredQuestion;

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
        Action? onApprove = null,
        Action? onReject = null,
        Action? onRevise = null)
        : this()
    {
        ArgumentNullException.ThrowIfNull(item);
        _onApprove = onApprove;
        _onReject = onReject;
        _onRevise = onRevise;
        _rawMarkdown = item.Decision.Markdown;
        HeaderTitle.Text = item.Decision.Title;
        HeaderSubtitle.Text = $"{item.Status} · {item.Version} · {item.Destination}";
        ReaderMarkdownView.Markdown = _rawMarkdown;

        DecisionIcon.IsVisible = true;
        FallbackIcon.IsVisible = false;
        DecisionActionBar.IsVisible = item.CanDecide;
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

    private void ApproveClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        _onApprove?.Invoke();
    }

    private void RejectClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        _onReject?.Invoke();
    }

    private void ReviseClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        _onRevise?.Invoke();
    }
}