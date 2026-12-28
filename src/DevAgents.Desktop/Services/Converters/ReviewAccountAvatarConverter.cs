// -----------------------------------------------------------------------
// <copyright file="ReviewAccountAvatarConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class ReviewAccountAvatarConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [NativeAccount { AvatarUrl: { } url, }, ObservedReview review, WorkspaceBrowserViewModel model, _])
        {
            return null;
        }

        var project = model.ReviewProject(review);
        if (project?.Reviews?.AccountAvatars?.TryGetValue(url.OriginalString, out var reviewData) == true)
        {
            return ProjectAvatarImages.GetBase64(reviewData);
        }

        return project?.Issues.AccountAvatars?.TryGetValue(url.OriginalString, out var issueData) == true
            ? ProjectAvatarImages.GetBase64(issueData) : null;
    }
}