// -----------------------------------------------------------------------
// <copyright file="CustomThemeColorItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class CustomThemeColorItem : ObservableObject
{
    private static readonly SolidColorBrush[] _quickSwatchBrushes =
    [
        new(Color.Parse("#2563D5")),
        new(Color.Parse("#3B82F6")),
        new(Color.Parse("#1F7A8C")),
        new(Color.Parse("#237A57")),
        new(Color.Parse("#6D54C4")),
        new(Color.Parse("#C66A1D")),
        new(Color.Parse("#B84747")),
        new(Color.Parse("#A16207")),
        new(Color.Parse("#FFFFFF")),
        new(Color.Parse("#F4F6FA")),
        new(Color.Parse("#222936")),
        new(Color.Parse("#191F29")),
    ];

    private readonly Action<string, string?, bool> _onColorChanged;

    private Color _currentColor;

    private string _lastValidHex = "";

    private bool _syncing;

    private bool _hslDirty = true;

    private bool _hasPendingSliderChange;

    public CustomThemeColorItem(
        string key,
        string label,
        in Color baseColor,
        in Color currentColor,
        Action<string, string?, bool> onColorChanged)
    {
        Key = key;
        Label = label;
        _onColorChanged = onColorChanged;
        BaseHex = DesktopThemePalettes.FormatHex(in baseColor);
        _currentColor = currentColor;
        _lastValidHex = DesktopThemePalettes.FormatHex(in currentColor);
        HexText = _lastValidHex;
        SwatchBrush = new(currentColor);
        IsOverridden = !string.Equals(BaseHex, _lastValidHex, StringComparison.OrdinalIgnoreCase);
    }

    public string Key { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    public string BaseHex { get; private set; }

    public static IReadOnlyList<SolidColorBrush> QuickSwatchBrushes
    {
        get
        {
            return _quickSwatchBrushes;
        }
    }

    public SolidColorBrush SwatchBrush { get; }

    [ObservableProperty]
    public partial string HexText { get; set; }

    [ObservableProperty]
    public partial bool IsOverridden { get; set; }

    [ObservableProperty]
    public partial double Hue { get; set; }

    [ObservableProperty]
    public partial double Saturation { get; set; }

    [ObservableProperty]
    public partial double Lightness { get; set; }

    public void Sync(string label, in Color baseColor, in Color currentColor)
    {
        if (!string.Equals(Label, label, StringComparison.Ordinal))
        {
            Label = label;
        }

        var baseHex = DesktopThemePalettes.FormatHex(in baseColor);
        var currentHex = DesktopThemePalettes.FormatHex(in currentColor);
        if (string.Equals(BaseHex, baseHex, StringComparison.Ordinal)
            && _currentColor == currentColor
            && string.Equals(_lastValidHex, currentHex, StringComparison.Ordinal))
        {
            return;
        }

        _syncing = true;
        try
        {
            BaseHex = baseHex;
            _currentColor = currentColor;
            _lastValidHex = currentHex;
            HexText = currentHex;
            if (SwatchBrush.Color != currentColor)
            {
                SwatchBrush.Color = currentColor;
            }

            IsOverridden = !string.Equals(baseHex, currentHex, StringComparison.OrdinalIgnoreCase);
            _hslDirty = true;
            _hasPendingSliderChange = false;
        }
        finally
        {
            _syncing = false;
        }
    }

    public void PreparePicker()
    {
        if (!_hslDirty)
        {
            return;
        }

        _syncing = true;
        try
        {
            var hsl = new HslColor(_currentColor);
            Hue = Math.Round(hsl.H, 1);
            Saturation = Math.Round(hsl.S * 100.0, 1);
            Lightness = Math.Round(hsl.L * 100.0, 1);
            _hslDirty = false;
        }
        finally
        {
            _syncing = false;
        }
    }

    partial void OnHueChanged(double value)
    {
        ApplyHslChange();
    }

    partial void OnSaturationChanged(double value)
    {
        ApplyHslChange();
    }

    partial void OnLightnessChanged(double value)
    {
        ApplyHslChange();
    }

    public void CommitHexText()
    {
        var candidate = HexText?.Trim() ?? "";
        if (!candidate.StartsWith('#', StringComparison.Ordinal) && candidate.Length is 6 or 8)
        {
            candidate = "#" + candidate;
        }

        if (!CustomThemePalette.IsValidHexColor(candidate))
        {
            HexText = _lastValidHex;
            return;
        }

        ApplyHexInternal(candidate.ToUpperInvariant(), persist: true);
    }

    [RelayCommand]
    private void ApplyQuickSwatch(SolidColorBrush? brush)
    {
        if (brush is null)
        {
            return;
        }

        var color = brush.Color;
        ApplyHexInternal(DesktopThemePalettes.FormatHex(in color), persist: true);
    }

    [RelayCommand]
    private void Reset()
    {
        ApplyHexInternal(BaseHex, persist: true);
    }

    public void CommitPending()
    {
        if (!_hasPendingSliderChange)
        {
            return;
        }

        _hasPendingSliderChange = false;
        _onColorChanged(Key, IsOverridden ? _lastValidHex : null, true);
    }

    private void ApplyHslChange()
    {
        if (_syncing)
        {
            return;
        }

        var color = HslColor.ToRgb(
            Math.Clamp(Hue, 0.0, 360.0),
            Math.Clamp(Saturation, 0.0, 100.0) / 100.0,
            Math.Clamp(Lightness, 0.0, 100.0) / 100.0,
            _currentColor.A / 255.0);
        var hex = DesktopThemePalettes.FormatHex(in color);
        _syncing = true;
        try
        {
            _currentColor = color;
            _lastValidHex = hex;
            HexText = hex;
            SwatchBrush.Color = color;
            IsOverridden = !string.Equals(BaseHex, hex, StringComparison.OrdinalIgnoreCase);
            _hslDirty = false;
            _hasPendingSliderChange = true;
        }
        finally
        {
            _syncing = false;
        }

        _onColorChanged(Key, IsOverridden ? hex : null, false);
    }

    private void ApplyHexInternal(string normalizedHex, bool persist)
    {
        var color = Color.Parse(normalizedHex);
        _syncing = true;
        try
        {
            _currentColor = color;
            _lastValidHex = normalizedHex;
            HexText = normalizedHex;
            if (SwatchBrush.Color != color)
            {
                SwatchBrush.Color = color;
            }

            IsOverridden = !string.Equals(BaseHex, normalizedHex, StringComparison.OrdinalIgnoreCase);
            var hsl = new HslColor(color);
            Hue = Math.Round(hsl.H, 1);
            Saturation = Math.Round(hsl.S * 100.0, 1);
            Lightness = Math.Round(hsl.L * 100.0, 1);
            _hslDirty = false;
            _hasPendingSliderChange = false;
        }
        finally
        {
            _syncing = false;
        }

        _onColorChanged(Key, IsOverridden ? normalizedHex : null, persist);
    }
}