// -----------------------------------------------------------------------
// <copyright file="IssuePreparingConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class IssuePreparingConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (parameter is "SourceChange")
        {
            return values is [var task, WorkspaceBrowserViewModel owner, int,] ? owner.SourceChangeText(task) : "";
        }

        if (values is not [ObservedIssue issue, WorkspaceBrowserViewModel browser, int,])
        {
            return parameter is "NotPreparing" ? false : null;
        }

        var state = browser.PreparationFor(issue);
        return parameter switch
        {
            "NotPreparing" => !state.Disabled,
            "Tooltip" => state.Detail,
            _ => state.Text,
        };
    }
}