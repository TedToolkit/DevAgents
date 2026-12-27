// -----------------------------------------------------------------------
// <copyright file="ChatQuestionCard.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ChatQuestionCard : UserControl
{
    public static readonly StyledProperty<ICommand?> SubmitCommandProperty =
        AvaloniaProperty.Register<ChatQuestionCard, ICommand?>(nameof(SubmitCommand));

    public ChatQuestionCard()
    {
        InitializeComponent();
    }

    public ICommand? SubmitCommand
    {
        get
        {
            return GetValue(SubmitCommandProperty);
        }

        set
        {
            SetValue(SubmitCommandProperty, value);
        }
    }

    private void CustomAnswerKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || args.KeyModifiers != KeyModifiers.None || DataContext is not ChatQuestionCardViewModel card)
        {
            return;
        }

        if (card.ShowNextActionButton)
        {
            card.NextUnansweredQuestionCommand.Execute(null);
            args.Handled = true;
            return;
        }

        if (!card.CanSubmit)
        {
            return;
        }

        var command = SubmitCommand
            ?? (this.FindAncestorOfType<MainWindow>()?.DataContext as WorkspaceViewModel)?.SubmitChatQuestionsCommand;
        if (command is null)
        {
            return;
        }

        command.Execute(null);
        args.Handled = true;
    }
}