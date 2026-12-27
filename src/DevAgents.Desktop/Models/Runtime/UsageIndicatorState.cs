// -----------------------------------------------------------------------
// <copyright file="UsageIndicatorState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal enum UsageIndicatorState
{
    Normal = 0,

    UsingCredits = 1,

    Exhausted = 2,

    Unavailable = 3,
}