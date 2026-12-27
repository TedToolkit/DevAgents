// -----------------------------------------------------------------------
// <copyright file="RuntimeBrandLogo.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Controls;

internal sealed partial class RuntimeBrandLogo : UserControl
{
    public static readonly StyledProperty<RuntimeKind> RuntimeProperty =
        AvaloniaProperty.Register<RuntimeBrandLogo, RuntimeKind>(nameof(Runtime), RuntimeKind.Codex);

    public static readonly StyledProperty<IBrush?> IconBrushProperty =
        AvaloniaProperty.Register<RuntimeBrandLogo, IBrush?>(nameof(IconBrush));

    static RuntimeBrandLogo()
    {
        RuntimeProperty.Changed.AddClassHandler<RuntimeBrandLogo>((control, _) => control.UpdateMark());
    }

    public RuntimeBrandLogo()
    {
        InitializeComponent();
        UpdateMark();
    }

    public RuntimeKind Runtime
    {
        get
        {
            return GetValue(RuntimeProperty);
        }

        set
        {
            SetValue(RuntimeProperty, value);
        }
    }

    public IBrush? IconBrush
    {
        get
        {
            return GetValue(IconBrushProperty);
        }

        set
        {
            SetValue(IconBrushProperty, value);
        }
    }

    private void UpdateMark()
    {
        CodexMark.IsVisible = Runtime == RuntimeKind.Codex;
        ClaudeMark.IsVisible = Runtime == RuntimeKind.ClaudeCode;
        GeminiMark.IsVisible = Runtime is RuntimeKind.Gemini or RuntimeKind.Antigravity;
        AcpMark.IsVisible = Runtime == RuntimeKind.Acp;
    }
}