// -----------------------------------------------------------------------
// <copyright file="TaskFieldValidationBadge.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskFieldValidationBadge : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<TaskConfirmationItem>?> IssuesProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, IReadOnlyList<TaskConfirmationItem>?>(nameof(Issues));

    public static readonly StyledProperty<string> FieldAreaProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, string>(nameof(FieldArea), "");

    public static readonly StyledProperty<bool> ShowAiAssistProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, bool>(nameof(ShowAiAssist), true);

    public static readonly StyledProperty<bool> ShowLabelProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, bool>(nameof(ShowLabel));

    public static readonly StyledProperty<ICommand?> SuggestCommandProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, ICommand?>(nameof(SuggestCommand));

    public static readonly StyledProperty<ICommand?> ResolveCommandProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, ICommand?>(nameof(ResolveCommand));

    public static readonly StyledProperty<bool> CanResolveProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, bool>(nameof(CanResolve), true);

    public static readonly StyledProperty<bool> IsSuggestingProperty =
        AvaloniaProperty.Register<TaskFieldValidationBadge, bool>(nameof(IsSuggesting));

    public static readonly DirectProperty<TaskFieldValidationBadge, bool> HasIssuesProperty =
        AvaloniaProperty.RegisterDirect<TaskFieldValidationBadge, bool>(nameof(HasIssues), o => o.HasIssues);

    private bool _hasIssues;

    static TaskFieldValidationBadge()
    {
        IssuesProperty.Changed.AddClassHandler<TaskFieldValidationBadge>((badge, _) => badge.UpdateHasIssues());
    }

    public TaskFieldValidationBadge()
    {
        InitializeComponent();
    }

    public IReadOnlyList<TaskConfirmationItem>? Issues
    {
        get
        {
            return GetValue(IssuesProperty);
        }

        set
        {
            SetValue(IssuesProperty, value);
        }
    }

    public string FieldArea
    {
        get
        {
            return GetValue(FieldAreaProperty);
        }

        set
        {
            SetValue(FieldAreaProperty, value);
        }
    }

    public bool ShowAiAssist
    {
        get
        {
            return GetValue(ShowAiAssistProperty);
        }

        set
        {
            SetValue(ShowAiAssistProperty, value);
        }
    }

    public bool ShowLabel
    {
        get
        {
            return GetValue(ShowLabelProperty);
        }

        set
        {
            SetValue(ShowLabelProperty, value);
        }
    }

    public ICommand? SuggestCommand
    {
        get
        {
            return GetValue(SuggestCommandProperty);
        }

        set
        {
            SetValue(SuggestCommandProperty, value);
        }
    }

    public ICommand? ResolveCommand
    {
        get
        {
            return GetValue(ResolveCommandProperty);
        }

        set
        {
            SetValue(ResolveCommandProperty, value);
        }
    }

    public bool CanResolve
    {
        get
        {
            return GetValue(CanResolveProperty);
        }

        set
        {
            SetValue(CanResolveProperty, value);
        }
    }

    public bool IsSuggesting
    {
        get
        {
            return GetValue(IsSuggestingProperty);
        }

        set
        {
            SetValue(IsSuggestingProperty, value);
        }
    }

    public bool HasIssues
    {
        get
        {
            return _hasIssues;
        }

        private set
        {
            SetAndRaise(HasIssuesProperty, ref _hasIssues, value);
        }
    }

    private void UpdateHasIssues()
    {
        HasIssues = Issues is { Count: > 0, };
    }
}