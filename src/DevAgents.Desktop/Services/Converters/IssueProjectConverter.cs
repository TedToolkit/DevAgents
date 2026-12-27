// -----------------------------------------------------------------------
// <copyright file="IssueProjectConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal sealed class IssueProjectConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [ObservedIssue issue, WorkspaceBrowserViewModel model, _])
        {
            return parameter is "Icon" ? MaterialIconKind.SourceRepository : "";
        }

        if (parameter is "Icon")
        {
            return model.IssueProject(issue)?.Registration.Identity.Provider switch
            {
                RepositoryPlatform.GitHub => MaterialIconKind.Github,
                RepositoryPlatform.GitLab => MaterialIconKind.Gitlab,
                _ => MaterialIconKind.SourceRepository,
            };
        }

        return parameter switch
        {
            "Name" => model.IssueProjectName(issue),
            "Tooltip" => model.IssueProjectTooltip(issue),
            _ => model.IssueProjectPath(issue),
        };
    }
}