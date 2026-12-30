// -----------------------------------------------------------------------
// <copyright file="App.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Fonts;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop;

internal sealed class App : Avalonia.Application
{
    internal static FontFamily DesktopFont { get; } = new("fonts:DevAgents#Maple Mono Normal NL CN");

    public override void Initialize()
    {
#pragma warning disable CA2000 // FontManager owns registered collections and disposes them on replacement or shutdown.
        FontManager.Current.AddFontCollection(new DesktopFontCollection());
#pragma warning restore CA2000
        AvaloniaXamlLoader.Load(this);
        Resources["DefaultFontFamily"] = DesktopFont;
        Resources["MarkdownCodeFontFamily"] = DesktopFont;
        ThemeBrushes.Attach(this);
        DesktopLocalizationResources.Apply(this);
        PopupCoordinator.Initialize();
    }

    private sealed class DesktopFontCollection : EmbeddedFontCollection
    {
        public DesktopFontCollection()
            : base(new Uri("fonts:DevAgents"), new Uri("avares://DevAgents.Desktop/Assets/Fonts/MapleMonoCN"))
        {
        }

        public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
            [NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            // "Normal" is part of the embedded family name. Avalonia's name normalization strips it as a style.
            return TryGetGlyphTypeface(familyName, new FontCollectionKey(style, weight, stretch),
                allowNearestMatch: true, out glyphTypeface);
        }
    }
}