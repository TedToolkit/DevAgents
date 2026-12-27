// -----------------------------------------------------------------------
// <copyright file="CustomThemeColorGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.ViewModels;

internal sealed record CustomThemeColorGroup(string Title, IReadOnlyList<CustomThemeColorItem> Items);