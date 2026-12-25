// -----------------------------------------------------------------------
// <copyright file="TaskFieldSuggestionOptionItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Models;

internal sealed record TaskFieldSuggestionOptionItem(
    TaskFieldSuggestionOption Option,
    string PreviewText,
    ChatFieldSuggestionCard? Card = null);