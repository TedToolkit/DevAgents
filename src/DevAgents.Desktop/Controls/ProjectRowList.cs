// -----------------------------------------------------------------------
// <copyright file="ProjectRowList.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace DevAgents.Desktop.Controls;

/// <summary>Uses the fixed row template itself as the recyclable container for a project list.</summary>
internal sealed class ProjectRowList : ItemsControl
{
    public ProjectRowList()
    {
        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel());
    }

    protected override Type StyleKeyOverride
    {
        get
        {
            return typeof(ItemsControl);
        }
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    {
        // ItemsControl assigns the current DataContext on every reuse. A ContentPresenter would
        // discard its child when the virtualizing panel clears the old item.
        return ItemTemplate?.Build(item) ?? throw new InvalidOperationException("A project row template is required.");
    }
}