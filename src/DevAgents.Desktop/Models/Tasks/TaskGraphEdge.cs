// -----------------------------------------------------------------------
// <copyright file="TaskGraphEdge.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;

namespace DevAgents.Desktop.Models;

internal sealed record TaskGraphEdge(Point Start, Point End);