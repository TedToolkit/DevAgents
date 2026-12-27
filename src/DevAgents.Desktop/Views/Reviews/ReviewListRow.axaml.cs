// -----------------------------------------------------------------------
// <copyright file="ReviewListRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewListRow : UserControl
{
    public static readonly StyledProperty<ManagedReview?> ReviewProperty =
        AvaloniaProperty.Register<ReviewListRow, ManagedReview?>(nameof(Review));

    public static readonly StyledProperty<string?> ProjectPathProperty =
        AvaloniaProperty.Register<ReviewListRow, string?>(nameof(ProjectPath));

    public ReviewListRow()
    {
        InitializeComponent();
    }

    public ManagedReview? Review
    {
        get
        {
            return GetValue(ReviewProperty);
        }

        set
        {
            SetValue(ReviewProperty, value);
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
}