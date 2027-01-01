// -----------------------------------------------------------------------
// <copyright file="DevAgentsLogo.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
#if DEBUG
using Avalonia.Media.Imaging;
using Avalonia.Platform;
#endif

namespace DevAgents.Desktop.Controls;

internal sealed partial class DevAgentsLogo : UserControl
{
#if DEBUG
    private static readonly Bitmap _debugIcon = LoadDebugIcon();

    private static Bitmap LoadDebugIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://DevAgents.Desktop/Assets/icon.png"));
        return new(stream);
    }
#endif

    public DevAgentsLogo()
    {
#if DEBUG
        Content = new Image() { Source = _debugIcon, };
#else
        InitializeComponent();
#endif
    }
}