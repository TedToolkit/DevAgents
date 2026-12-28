// -----------------------------------------------------------------------
// <copyright file="CustomThemeColorGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class CustomThemeColorGroup : ObservableObject
{
    public CustomThemeColorGroup(string title, IReadOnlyList<CustomThemeColorItem> items)
    {
        Title = title;
        Items = items;
    }

    [ObservableProperty]
    public partial string Title { get; set; }

    public IReadOnlyList<CustomThemeColorItem> Items { get; }

    public void SetTitle(string title)
    {
        if (string.Equals(Title, title, StringComparison.Ordinal))
        {
            return;
        }

        Title = title;
    }
}