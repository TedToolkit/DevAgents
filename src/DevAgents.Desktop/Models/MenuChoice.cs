// -----------------------------------------------------------------------
// <copyright file="MenuChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record MenuChoice(string Label, object Value, MaterialIconKind? Icon = null);