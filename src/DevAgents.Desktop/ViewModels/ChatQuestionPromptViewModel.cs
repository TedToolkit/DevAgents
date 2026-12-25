// -----------------------------------------------------------------------
// <copyright file="ChatQuestionPromptViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatQuestionPromptViewModel : ObservableObject
{
    private readonly Action _onChanged;

    public ChatQuestionPromptViewModel(ChatQuestion question, int number, bool showNumber, Action onChanged)
    {
        Id = question.Id;
        Prompt = question.Prompt;
        AllowMultiple = question.AllowMultiple;
        ShowNumber = showNumber;
        NumberLabel = $"{number}.";
        _onChanged = onChanged;

        var choices = new List<ChatQuestionChoiceViewModel>(question.Options.Count + (question.AllowCustomAnswer ? 1 : 0));
        foreach (var option in question.Options)
        {
            choices.Add(new(option.Label, option.Description, option.IsRecommended, question.AllowMultiple, isOther: false,
                OnChoiceChanged));
        }

        if (question.AllowCustomAnswer)
        {
            OtherChoice = new(Localization.Chat.QuestionOther, null, isRecommended: false, question.AllowMultiple, isOther: true,
                OnChoiceChanged);
            choices.Add(OtherChoice);
        }

        Choices = choices;
    }

    public string Id { get; }

    public string Prompt { get; }

    public bool AllowMultiple { get; }

    public bool ShowNumber { get; }

    public string NumberLabel { get; }

    public IReadOnlyList<ChatQuestionChoiceViewModel> Choices { get; }

    public ChatQuestionChoiceViewModel? OtherChoice { get; }

    [ObservableProperty]
    public partial string CustomAnswer { get; set; } = "";

    public bool IsOtherSelected
    {
        get
        {
            return OtherChoice?.IsSelected == true;
        }
    }

    public bool HasAnswer
    {
        get
        {
            var hasPreset = Choices.Any(choice => !choice.IsOther && choice.IsSelected);
            var hasOther = IsOtherSelected && !string.IsNullOrWhiteSpace(CustomAnswer);
            return hasPreset || hasOther;
        }
    }

    [RelayCommand]
    private void ToggleChoice(ChatQuestionChoiceViewModel? choice)
    {
        if (choice is null)
        {
            return;
        }

        if (AllowMultiple)
        {
            choice.IsSelected = !choice.IsSelected;
            return;
        }

        foreach (var item in Choices)
        {
            item.IsSelected = ReferenceEquals(item, choice);
        }
    }

    internal string BuildAnswerLine(bool includePrompt)
    {
        var parts = new List<string>();
        foreach (var choice in Choices)
        {
            if (!choice.IsSelected)
            {
                continue;
            }

            if (choice.IsOther)
            {
                if (!string.IsNullOrWhiteSpace(CustomAnswer))
                {
                    parts.Add(CustomAnswer.Trim());
                }
            }
            else
            {
                parts.Add(choice.Label);
            }
        }

        var value = string.Join(", ", parts);
        return includePrompt ? $"- {Prompt}: {value}" : value;
    }

    partial void OnCustomAnswerChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && OtherChoice is { IsSelected: false, })
        {
            ToggleChoice(OtherChoice);
            return;
        }

        _onChanged();
    }

    private void OnChoiceChanged()
    {
        OnPropertyChanged(nameof(IsOtherSelected));
        OnPropertyChanged(nameof(HasAnswer));
        _onChanged();
    }
}