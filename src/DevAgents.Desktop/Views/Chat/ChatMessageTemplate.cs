// -----------------------------------------------------------------------
// <copyright file="ChatMessageTemplate.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Templates;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Views;

/// <summary>Builds only the applicable message body. A recycled row can change author or become an action.</summary>
internal sealed class ChatMessageTemplate : IDataTemplate
{
    public IDataTemplate Owner { get; set; } = null!;

    public IDataTemplate Preset { get; set; } = null!;

    public IDataTemplate Agent { get; set; } = null!;

    public IDataTemplate Harness { get; set; } = null!;

    public IDataTemplate Action { get; set; } = null!;

    public bool Match(object? data)
    {
        return data is ChatMessageItem;
    }

    public Control? Build(object? param)
    {
        if (param is not ChatMessageItem message)
        {
            return null;
        }

        var template = message switch
        {
            { IsOwner: true, } => Owner,
            { IsPresetTrigger: true, } => Preset,
            { IsAgent: true, } => Agent,
            { IsHarness: true, } => Harness,
            _ => null,
        };
        var panel = new Panel();
        if (template?.Build(message) is { } body)
        {
            panel.Children.Add(body);
        }

        if (message.IsActionEvent && Action.Build(message) is { } action)
        {
            panel.Children.Add(action);
        }

        return new Border() { Classes = { "chatMessageRow", }, Margin = new(0, 0, 0, 2), Child = panel, };
    }
}