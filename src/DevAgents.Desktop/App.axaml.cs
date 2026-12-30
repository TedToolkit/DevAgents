// -----------------------------------------------------------------------
// <copyright file="App.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop;

internal sealed class App : Avalonia.Application
{
    internal static FontFamily DesktopFont { get; } = new("avares://DevAgents.Desktop/Assets/Fonts/MapleMonoCN#Maple Mono Normal NL CN");

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Resources["DefaultFontFamily"] = DesktopFont;
        Resources["MarkdownCodeFontFamily"] = DesktopFont;
        ThemeBrushes.Attach(this);
        DesktopLocalizationResources.Apply(this);
        PopupCoordinator.Initialize();
    }
}