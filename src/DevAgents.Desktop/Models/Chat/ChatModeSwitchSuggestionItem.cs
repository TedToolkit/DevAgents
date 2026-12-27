// -----------------------------------------------------------------------
// <copyright file="ChatModeSwitchSuggestionItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record ChatModeSwitchSuggestionItem(
    ChatModeSwitchSuggestion Suggestion,
    string ActionLabel,
    MaterialIconKind TargetIcon)
{
    public string Reason
    {
        get
        {
            return Suggestion.Reason;
        }
    }
}