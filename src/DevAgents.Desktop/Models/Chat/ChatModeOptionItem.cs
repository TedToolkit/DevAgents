// -----------------------------------------------------------------------
// <copyright file="ChatModeOptionItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record ChatModeOptionItem(
    ChatModeDefinition Definition,
    string Label,
    string Description,
    string Placeholder,
    MaterialIconKind Icon,
    bool IsSelected,
    IBrush? IconBrush = null)
{
    public IBrush DisplayIconBrush
    {
        get
        {
            return IconBrush ?? Services.ThemeBrushes.IconCategoryAi;
        }
    }

    public ChatModeId Id
    {
        get
        {
            return Definition.Id;
        }
    }

    public bool IsZeroTyping
    {
        get
        {
            return Definition.InputRequirement != ChatModeInputRequirement.Required;
        }
    }

    public bool AutoRunOnSelect
    {
        get
        {
            return Definition.ShowAsQuickPreset && IsZeroTyping;
        }
    }

    public bool IsDeterministic
    {
        get
        {
            return Definition.ExecutionKind == ChatModeExecutionKind.Deterministic;
        }
    }

    public string TrailingIconTooltip
    {
        get
        {
            if (IsDeterministic)
            {
                return Localization.Chat.ModeInstantLocalTip;
            }

            return IsZeroTyping
                ? Localization.Chat.ModeInstantAiTip
                : Localization.Chat.ModeInteractiveTip;
        }
    }
}