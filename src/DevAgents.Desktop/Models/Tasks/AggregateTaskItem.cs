// -----------------------------------------------------------------------
// <copyright file="AggregateTaskItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record AggregateTaskItem(string ProjectPath, string ProjectName, string FullName, PreparedTask Task,
    TaskSelectionKey Selection, ICommand Open, bool IsRunning = false);