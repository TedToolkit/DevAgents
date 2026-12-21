// -----------------------------------------------------------------------
// <copyright file="PrototypeMessage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeMessage(string Author, string Text, string ActionLabel = "", IRelayCommand? Action = null)
{
    public bool HasAction
    {
        get
        {
            return Action is not null;
        }
    }

    public string Initial
    {
        get
        {
            return Author[..1];
        }
    }

    public IBrush RoleBrush
    {
        get
        {
            return Author switch
            {
                "Planner" => Brushes.CornflowerBlue,
                "Developer" => Brushes.SeaGreen,
                "Reviewer" or "PR/MR Reviewer" => Brushes.MediumPurple,
                "Discovery agent" => Brushes.DarkOrange,
                "Issue Author" => Brushes.DarkOrange,
                "You" => Brushes.SlateGray,
                _ => Brushes.SteelBlue,
            };
        }
    }
}