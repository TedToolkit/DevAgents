// -----------------------------------------------------------------------
// <copyright file="ReviewReferenceConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class ReviewReferenceConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [ObservedReview source, IReadOnlyList<ManagedReview> reviews] || reviews.Count == 0)
        {
            return null;
        }

        foreach (var review in reviews)
        {
            if (review.NativeId == source.PullRequest.Id && review.NativeUrl == source.PullRequest.Url)
            {
                return review.Reference;
            }
        }

        return null;
    }
}