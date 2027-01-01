// -----------------------------------------------------------------------
// <copyright file="DesktopShortcutGroup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record DesktopShortcutGroup(string Title, IReadOnlyList<DesktopShortcutItem> Items);