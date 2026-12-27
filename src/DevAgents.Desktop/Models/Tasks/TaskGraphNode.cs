// -----------------------------------------------------------------------
// <copyright file="TaskGraphNode.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

namespace DevAgents.Desktop.Models;

internal sealed record TaskGraphNode(string Reference, string Title, string Context, string Status,
    double X, double Y, double Height, ICommand? Open, object? Row);