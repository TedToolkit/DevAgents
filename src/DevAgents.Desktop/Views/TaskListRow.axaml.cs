// -----------------------------------------------------------------------
// <copyright file="TaskListRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskListRow : UserControl
{
    public static readonly StyledProperty<PreparedTask?> TaskProperty =
        AvaloniaProperty.Register<TaskListRow, PreparedTask?>(nameof(Task));

    public static readonly StyledProperty<string?> ProjectPathProperty =
        AvaloniaProperty.Register<TaskListRow, string?>(nameof(ProjectPath));

    public static readonly StyledProperty<string?> StatusProperty =
        AvaloniaProperty.Register<TaskListRow, string?>(nameof(Status));

    public TaskListRow()
    {
        InitializeComponent();
    }

    public PreparedTask? Task
    {
        get
        {
            return GetValue(TaskProperty);
        }

        set
        {
            SetValue(TaskProperty, value);
        }
    }

    public string? ProjectPath
    {
        get
        {
            return GetValue(ProjectPathProperty);
        }

        set
        {
            SetValue(ProjectPathProperty, value);
        }
    }

    public string? Status
    {
        get
        {
            return GetValue(StatusProperty);
        }

        set
        {
            SetValue(StatusProperty, value);
        }
    }
}