// -----------------------------------------------------------------------
// <copyright file="App.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Markup.Xaml;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop;

internal sealed class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ThemeBrushes.Attach(this);
        DesktopLocalizationResources.Apply(this);
        PopupCoordinator.Initialize();
    }
}