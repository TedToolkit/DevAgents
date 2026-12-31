// -----------------------------------------------------------------------
// <copyright file="QuestionAnswers.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

internal sealed class QuestionAnswers(Guid messageId, IReadOnlyList<ChatQuestion> questions)
{
    private readonly HashSet<(int Page, int Choice)> _selected = [];

    private readonly string?[] _custom = new string?[questions.Count];

    public Guid MessageId { get; } = messageId;

    public int Page { get; set; }

    public ChatQuestion Current
    {
        get
        {
            return questions[Page];
        }
    }

    public string Custom
    {
        get
        {
            return _custom[Page] ?? "";
        }

        set
        {
            _custom[Page] = value;
            if (Current.AllowMultiple || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            _selected.RemoveWhere(item => item.Page == Page);
        }
    }

    public bool Selected(int index)
    {
        return _selected.Contains((Page, index));
    }

    public void Toggle(int index)
    {
        if (_selected.Remove((Page, index)))
        {
            return;
        }

        if (!Current.AllowMultiple)
        {
            _selected.RemoveWhere(item => item.Page == Page);
            _custom[Page] = null;
        }

        _selected.Add((Page, index));
    }

    public bool Answered(int page)
    {
        return _selected.Any(item => item.Page == page) || !string.IsNullOrWhiteSpace(_custom[page]);
    }

    public string BuildText()
    {
        return string.Join(Environment.NewLine, questions.Select((question, page) =>
        {
            var values = question.Options.Where((_, i) => _selected.Contains((page, i))).Select(item => item.Label).ToList();
            if (!string.IsNullOrWhiteSpace(_custom[page]))
            {
                values.Add(_custom[page]!.Trim());
            }

            return $"- {question.Prompt}: {string.Join(", ", values)}";
        }));
    }
}