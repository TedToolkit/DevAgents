// -----------------------------------------------------------------------
// <copyright file="TaskGraphItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record TaskGraphItem(TaskSelectionKey Key, PreparedTask Task, string ProjectPath, string Status, ICommand Open, object Row);