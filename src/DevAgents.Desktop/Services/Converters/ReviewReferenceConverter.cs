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
        if (values is not [ObservedReview source, IReadOnlyList<ManagedReview> reviews])
        {
            return null;
        }

        var managed = reviews.FirstOrDefault(review => review.NativeUrl == source.PullRequest.Url
            && review.NativeId == source.PullRequest.Id);
        return managed?.Reference;
    }
}