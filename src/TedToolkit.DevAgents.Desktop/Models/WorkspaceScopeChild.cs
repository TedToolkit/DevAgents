// -----------------------------------------------------------------------
// <copyright file="WorkspaceScopeChild.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Material.Icons;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceScopeChild(string Name, string Detail, MaterialIconKind Icon, string Tooltip, ICommand Open);