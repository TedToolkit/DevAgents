// -----------------------------------------------------------------------
// <copyright file="IStatusSummaryChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal interface IStatusSummaryChoice
{
    object StatusKey { get; }

    string Label { get; }

    string Description { get; }

    bool HasDescription { get; }

    MaterialIconKind Icon { get; }

    IBrush Brush { get; }

    int Count { get; }

    bool HasCount { get; }

    double CountOpacity { get; }
}