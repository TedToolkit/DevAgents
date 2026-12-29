// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryArtifactGroupItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record TaskDeliveryArtifactGroupItem(
    string Title,
    string RelativePath,
    IReadOnlyList<object> Children)
{
    public int FileCount { get; } = Children.Sum(item => item is TaskDeliveryArtifactGroupItem folder ? folder.FileCount : 1);
}