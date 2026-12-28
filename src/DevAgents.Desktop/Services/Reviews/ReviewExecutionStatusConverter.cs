// -----------------------------------------------------------------------
// <copyright file="ReviewExecutionStatusConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class ReviewExecutionStatusConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2
            || values[0] is not ObservedReview review
            || values[1] is not WorkspaceBrowserViewModel browser)
        {
            return AvaloniaProperty.UnsetValue;
        }

        var status = browser.ResolveObservedReviewStatus(review);
        return (parameter as string) switch
        {
            "Icon" => ReviewStatusPresentation.Icon(status),
            "Brush" => ReviewStatusPresentation.Brush(status),
            "Text" => ReviewStatusPresentation.Text(status),
            "Tooltip" => $"{ReviewStatusPresentation.Text(status)} — {ReviewStatusPresentation.Description(status)}",
            "PrimaryText" => ReviewStatusPresentation.PrimaryActionText(status),
            "PrimaryIcon" => ReviewStatusPresentation.PrimaryActionIcon(status),
            "PrimaryIconBrush" => ReviewStatusPresentation.PrimaryActionBrush(status),
            "CanRunPrimary" => ReviewStatusPresentation.CanRunPrimary(status),
            "CanCancel" => ReviewStatusPresentation.CanCancel(status),
            _ => status,
        };
    }
}