// -----------------------------------------------------------------------
// <copyright file="StatusSummarySnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record StatusSummarySnapshot<TChoice>(
    TChoice[] All,
    TChoice[] Active,
    TChoice[] Archived,
    TChoice[] Highlights,
    int ActiveTotal,
    int ArchivedTotal);