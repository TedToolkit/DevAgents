// -----------------------------------------------------------------------
// <copyright file="ChatQuestionPromptViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatQuestionPromptViewModel : ObservableObject
{
    private readonly Action _onChanged;

    public ChatQuestionPromptViewModel(ChatQuestion question, int number, bool showNumber, Action onChanged)
    {
        Index = number - 1;
        Id = question.Id;
        Prompt = question.Prompt;
        AllowMultiple = question.AllowMultiple;
        AllowCustomAnswer = question.AllowCustomAnswer;
        ShowNumber = showNumber;
        NumberLabel = $"{number}.";
        _onChanged = onChanged;

        Choices = question.Options
            .Select(option => new ChatQuestionChoiceViewModel(
                option.Label,
                option.Description,
                option.IsRecommended,
                question.AllowMultiple,
                isOther: false,
                OnChoiceChanged))
            .ToArray();
    }

    public int Index { get; }

    public string Id { get; }

    public string Prompt { get; }

    public bool AllowMultiple { get; }

    public bool AllowCustomAnswer { get; }

    public bool ShowNumber { get; }

    public string NumberLabel { get; }

    public IReadOnlyList<ChatQuestionChoiceViewModel> Choices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnsweredNotCurrent))]
    public partial bool IsCurrent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomAnswer))]
    [NotifyPropertyChangedFor(nameof(CustomAnswerIcon))]
    [NotifyPropertyChangedFor(nameof(IsAnsweredNotCurrent))]
    public partial string CustomAnswer { get; set; } = "";

    public bool HasCustomAnswer
    {
        get
        {
            return AllowCustomAnswer && !string.IsNullOrWhiteSpace(CustomAnswer);
        }
    }

    public MaterialIconKind CustomAnswerIcon
    {
        get
        {
            if (AllowMultiple)
            {
                return HasCustomAnswer ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline;
            }

            return HasCustomAnswer ? MaterialIconKind.RadioboxMarked : MaterialIconKind.RadioboxBlank;
        }
    }

    public bool HasAnswer
    {
        get
        {
            return Choices.Any(choice => choice.IsSelected) || HasCustomAnswer;
        }
    }

    public bool IsAnsweredNotCurrent
    {
        get
        {
            return HasAnswer && !IsCurrent;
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

        if (string.IsNullOrEmpty(CustomAnswer))
        {
            return;
        }

        CustomAnswer = "";
    }

    internal string BuildAnswerLine(bool includePrompt)
    {
        var parts = new List<string>();
        foreach (var choice in Choices)
        {
            if (choice.IsSelected)
            {
                parts.Add(choice.Label);
            }
        }

        if (HasCustomAnswer)
        {
            parts.Add(CustomAnswer.Trim());
        }

        var value = string.Join(", ", parts);
        return includePrompt ? $"- {Prompt}: {value}" : value;
    }

    partial void OnCustomAnswerChanged(string value)
    {
        if (!AllowMultiple && !string.IsNullOrWhiteSpace(value))
        {
            foreach (var item in Choices)
            {
                item.IsSelected = false;
            }
        }

        OnPropertyChanged(nameof(HasAnswer));
        OnPropertyChanged(nameof(IsAnsweredNotCurrent));
        _onChanged();
    }

    private void OnChoiceChanged()
    {
        OnPropertyChanged(nameof(HasAnswer));
        OnPropertyChanged(nameof(IsAnsweredNotCurrent));
        _onChanged();
    }
}