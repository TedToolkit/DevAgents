// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffLineKind.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal enum TaskDeliveryDiffLineKind
{
    Context = 0,

    Added = 1,

    Removed = 2,

    HunkHeader = 3,

    FileHeader = 4,
}