// -----------------------------------------------------------------------
// <copyright file="TaskGraphNode.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

namespace DevAgents.Desktop.Models;

internal sealed record TaskGraphNode(string Reference, string Title, string Context, string Status,
    double X, double Y, double Height, ICommand? Open, object? Row);