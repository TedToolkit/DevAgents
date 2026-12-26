// -----------------------------------------------------------------------
// <copyright file="ChatQuestionCardViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatQuestionCardViewModel : ObservableObject
{
    public ChatQuestionCardViewModel(in Guid sourceMessageId, IReadOnlyList<ChatQuestion> questions, bool isPreparationClarification)
    {
        SourceMessageId = sourceMessageId;
        IsPreparationClarification = isPreparationClarification;
        var showNumbers = questions.Count > 1;
        Questions = questions
            .Select((question, index) => new ChatQuestionPromptViewModel(question, index + 1, showNumbers, OnQuestionChanged))
            .ToArray();
        if (Questions.Count == 0)
        {
            return;
        }

        Questions[0].IsCurrent = true;
    }

    public Guid SourceMessageId { get; }

    public bool IsPreparationClarification { get; }

    public IReadOnlyList<ChatQuestionPromptViewModel> Questions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentQuestion))]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyPropertyChangedFor(nameof(PageLabel))]
    [NotifyPropertyChangedFor(nameof(ShowNextActionButton))]
    [NotifyPropertyChangedFor(nameof(ShowSubmitActionButton))]
    public partial int CurrentIndex { get; set; }

    public ChatQuestionPromptViewModel CurrentQuestion
    {
        get
        {
            return Questions[CurrentIndex];
        }
    }

    public bool HasMultipleQuestions
    {
        get
        {
            return Questions.Count > 1;
        }
    }

    public bool CanGoPrevious
    {
        get
        {
            return CurrentIndex > 0;
        }
    }

    public bool CanGoNext
    {
        get
        {
            return CurrentIndex < Questions.Count - 1;
        }
    }

    public string PageLabel
    {
        get
        {
            var current = (CurrentIndex + 1).ToString(CultureInfo.CurrentCulture);
            var total = Questions.Count.ToString(CultureInfo.CurrentCulture);
            return $"{current} / {total}";
        }
    }

    public int AnsweredCount
    {
        get
        {
            return Questions.Count(question => question.HasAnswer);
        }
    }

    public string ProgressLabel
    {
        get
        {
            return Localization.Chat.QuestionProgress(
                AnsweredCount.ToString(CultureInfo.CurrentCulture),
                Questions.Count.ToString(CultureInfo.CurrentCulture));
        }
    }

    public bool CanSubmit
    {
        get
        {
            return Questions.Count > 0 && Questions.All(question => question.HasAnswer);
        }
    }

    public bool ShowNextActionButton
    {
        get
        {
            return HasMultipleQuestions && !CanSubmit && CurrentQuestion.HasAnswer;
        }
    }

    public bool ShowSubmitActionButton
    {
        get
        {
            return !ShowNextActionButton;
        }
    }

    [RelayCommand]
    private void PreviousQuestion()
    {
        if (!CanGoPrevious)
        {
            return;
        }

        CurrentIndex--;
    }

    [RelayCommand]
    private void NextQuestion()
    {
        if (!CanGoNext)
        {
            return;
        }

        CurrentIndex++;
    }

    [RelayCommand]
    private void NextUnansweredQuestion()
    {
        var nextIndex = FindNextUnansweredIndex(CurrentIndex);
        if (nextIndex < 0)
        {
            return;
        }

        CurrentIndex = nextIndex;
    }

    [RelayCommand]
    private void SelectQuestion(ChatQuestionPromptViewModel? question)
    {
        if (question is null || question.Index < 0 || question.Index >= Questions.Count)
        {
            return;
        }

        CurrentIndex = question.Index;
    }

    public string BuildAnswerText()
    {
        var includePrompt = Questions.Count > 1;
        return string.Join(Environment.NewLine, Questions.Select(question => question.BuildAnswerLine(includePrompt)));
    }

    partial void OnCurrentIndexChanged(int value)
    {
        for (var index = 0; index < Questions.Count; index++)
        {
            Questions[index].IsCurrent = index == value;
        }
    }

    private int FindNextUnansweredIndex(int fromIndex)
    {
        for (var offset = 1; offset < Questions.Count; offset++)
        {
            var candidate = (fromIndex + offset) % Questions.Count;
            if (!Questions[candidate].HasAnswer)
            {
                return candidate;
            }
        }

        return -1;
    }

    private void OnQuestionChanged(ChatQuestionPromptViewModel question, bool isSingleSelectChoicePicked)
    {
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(AnsweredCount));
        OnPropertyChanged(nameof(ProgressLabel));

        if (isSingleSelectChoicePicked && HasMultipleQuestions && !CanSubmit && CurrentIndex == question.Index)
        {
            NextUnansweredQuestion();
        }

        OnPropertyChanged(nameof(ShowNextActionButton));
        OnPropertyChanged(nameof(ShowSubmitActionButton));
    }
}