// -----------------------------------------------------------------------
// <copyright file="BulkActionChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record BulkActionChoice(BulkActionPreview Preview, ICommand Command, string Label, string? DisabledReason);