// -----------------------------------------------------------------------
// <copyright file="IssueAccountAvatarConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal sealed class IssueAccountAvatarConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values is [NativeAccount { AvatarUrl: { } url, }, ObservedIssue issue, WorkspaceBrowserViewModel model, _]
            && model.IssueProject(issue)?.Issues.AccountAvatars?.TryGetValue(url.OriginalString, out var data) == true
            ? ProjectAvatarImages.GetBase64(data) : null;
    }
}