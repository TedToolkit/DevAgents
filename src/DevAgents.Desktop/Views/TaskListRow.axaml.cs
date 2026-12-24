// -----------------------------------------------------------------------
// <copyright file="TaskListRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskListRow : UserControl
{
    public static readonly StyledProperty<PreparedTask?> TaskProperty =
        AvaloniaProperty.Register<TaskListRow, PreparedTask?>(nameof(Task));

    public static readonly StyledProperty<string?> ProjectPathProperty =
        AvaloniaProperty.Register<TaskListRow, string?>(nameof(ProjectPath));

    public static readonly StyledProperty<ICommand?> OpenCommandProperty =
        AvaloniaProperty.Register<TaskListRow, ICommand?>(nameof(OpenCommand));

    public static readonly StyledProperty<ICommand?> BranchCommandProperty =
        AvaloniaProperty.Register<TaskListRow, ICommand?>(nameof(BranchCommand));

    public static readonly StyledProperty<WorkspaceBrowserViewModel?> BrowserProperty =
        AvaloniaProperty.Register<TaskListRow, WorkspaceBrowserViewModel?>(nameof(Browser));

    public TaskListRow()
    {
        InitializeComponent();
    }

    public WorkspaceBrowserViewModel? Browser
    {
        get
        {
            return GetValue(BrowserProperty);
        }

        set
        {
            SetValue(BrowserProperty, value);
        }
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

    public ICommand? OpenCommand
    {
        get
        {
            return GetValue(OpenCommandProperty);
        }

        set
        {
            SetValue(OpenCommandProperty, value);
        }
    }

    public ICommand? BranchCommand
    {
        get
        {
            return GetValue(BranchCommandProperty);
        }

        set
        {
            SetValue(BranchCommandProperty, value);
        }
    }
}