// -----------------------------------------------------------------------
// <copyright file="ChatQuestionCardViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed class ChatQuestionCardViewModel : ObservableObject
{
    public ChatQuestionCardViewModel(in Guid sourceMessageId, IReadOnlyList<ChatQuestion> questions, bool isPreparationClarification)
    {
        SourceMessageId = sourceMessageId;
        IsPreparationClarification = isPreparationClarification;
        var showNumbers = questions.Count > 1;
        Questions = questions
            .Select((question, index) => new ChatQuestionPromptViewModel(question, index + 1, showNumbers, OnQuestionChanged))
            .ToArray();
    }

    public Guid SourceMessageId { get; }

    public bool IsPreparationClarification { get; }

    public IReadOnlyList<ChatQuestionPromptViewModel> Questions { get; }

    public bool CanSubmit
    {
        get
        {
            return Questions.Count > 0 && Questions.All(question => question.HasAnswer);
        }
    }

    public string BuildAnswerText()
    {
        var includePrompt = Questions.Count > 1;
        return string.Join(Environment.NewLine, Questions.Select(question => question.BuildAnswerLine(includePrompt)));
    }

    private void OnQuestionChanged()
    {
        OnPropertyChanged(nameof(CanSubmit));
    }
}