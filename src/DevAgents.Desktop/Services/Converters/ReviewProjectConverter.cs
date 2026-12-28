// -----------------------------------------------------------------------
// <copyright file="ReviewProjectConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal sealed class ReviewProjectConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [ObservedReview review, WorkspaceBrowserViewModel model, _])
        {
            return parameter is "Icon" ? MaterialIconKind.SourceRepository : "";
        }

        if (parameter is "Icon")
        {
            return model.ReviewProject(review)?.Registration.Identity.Provider switch
            {
                RepositoryPlatform.GitHub => MaterialIconKind.Github,
                RepositoryPlatform.GitLab => MaterialIconKind.Gitlab,
                _ => MaterialIconKind.SourceRepository,
            };
        }

        if (parameter is "NativeRef")
        {
            var number = review.PullRequest.Number.ToString(CultureInfo.InvariantCulture);
            return model.ReviewProject(review)?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                ? $"!{number}" : $"#{number}";
        }

        return parameter switch
        {
            "Name" => model.ReviewProjectName(review),
            "Tooltip" => model.ReviewProjectTooltip(review),
            _ => model.ReviewProjectPath(review),
        };
    }
}