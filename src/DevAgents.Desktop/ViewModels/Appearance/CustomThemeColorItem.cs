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

    private string _lastValidHex;

    private bool _syncing;

    public CustomThemeColorItem(
        string key,
        string label,
        string baseHex,
        string currentHex,
        Action<string, string?, bool> onColorChanged)
    {
        Key = key;
        Label = label;
        BaseHex = NormalizeHex(baseHex);
        _onColorChanged = onColorChanged;

        var normalized = NormalizeHex(currentHex);
        _currentColor = Color.Parse(normalized);
        _lastValidHex = normalized;
        HexText = normalized;
        SwatchBrush = new(_currentColor);
        IsOverridden = !string.Equals(BaseHex, normalized, StringComparison.OrdinalIgnoreCase);

        _syncing = true;
        try
        {
            var (h, s, l) = RgbToHsl(_currentColor);
            Hue = h;
            Saturation = s;
            Lightness = l;
        }
        finally
        {
            _syncing = false;
        }
    }

    public string Key { get; }

    public string Label { get; }

    public string BaseHex { get; }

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

        ApplyHexInternal(NormalizeHex(candidate), persist: true);
    }

    [RelayCommand]
    private void ApplyQuickSwatch(SolidColorBrush? brush)
    {
        if (brush is null)
        {
            return;
        }

        ApplyHexInternal(FormatHex(brush.Color), persist: true);
    }

    [RelayCommand]
    private void Reset()
    {
        ApplyHexInternal(BaseHex, persist: true);
    }

    public void CommitPending()
    {
        _onColorChanged(Key, IsOverridden ? _lastValidHex : null, true);
    }

    private void ApplyHslChange()
    {
        if (_syncing)
        {
            return;
        }

        var color = HslToRgb(Hue, Saturation, Lightness, _currentColor.A);
        var hex = FormatHex(color);
        _syncing = true;
        try
        {
            _currentColor = color;
            _lastValidHex = hex;
            HexText = hex;
            SwatchBrush.Color = color;
            IsOverridden = !string.Equals(BaseHex, hex, StringComparison.OrdinalIgnoreCase);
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
            SwatchBrush.Color = color;
            IsOverridden = !string.Equals(BaseHex, normalizedHex, StringComparison.OrdinalIgnoreCase);
            var (h, s, l) = RgbToHsl(color);
            Hue = h;
            Saturation = s;
            Lightness = l;
        }
        finally
        {
            _syncing = false;
        }

        _onColorChanged(Key, IsOverridden ? normalizedHex : null, persist);
    }

    private static string NormalizeHex(string value)
    {
        return value.Trim().ToUpperInvariant();
    }

    private static string FormatHex(in Color color)
    {
        return color.A < 255
            ? $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}"
            : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static (double H, double S, double L) RgbToHsl(in Color color)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 0.0001)
        {
            return (0, 0, Math.Round(l * 100.0, 1));
        }

        var d = max - min;
        var s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        double h;
        if (Math.Abs(max - r) < 0.0001)
        {
            h = ((g - b) / d) + (g < b ? 6.0 : 0.0);
        }
        else if (Math.Abs(max - g) < 0.0001)
        {
            h = ((b - r) / d) + 2.0;
        }
        else
        {
            h = ((r - g) / d) + 4.0;
        }

        h /= 6.0;
        return (Math.Round(h * 360.0, 1), Math.Round(s * 100.0, 1), Math.Round(l * 100.0, 1));
    }

    private static Color HslToRgb(double hueDegrees, double saturationPercent, double lightnessPercent, byte alpha)
    {
        var h = Math.Clamp(hueDegrees, 0.0, 360.0) / 360.0;
        var s = Math.Clamp(saturationPercent, 0.0, 100.0) / 100.0;
        var l = Math.Clamp(lightnessPercent, 0.0, 100.0) / 100.0;

        if (s < 0.0001)
        {
            var gray = (byte)Math.Round(l * 255.0);
            return Color.FromArgb(alpha, gray, gray, gray);
        }

        var q = l < 0.5 ? l * (1.0 + s) : l + s - (l * s);
        var p = (2.0 * l) - q;
        var r = HueToChannel(p, q, h + (1.0 / 3.0));
        var g = HueToChannel(p, q, h);
        var b = HueToChannel(p, q, h - (1.0 / 3.0));
        return Color.FromArgb(
            alpha,
            (byte)Math.Round(r * 255.0),
            (byte)Math.Round(g * 255.0),
            (byte)Math.Round(b * 255.0));
    }

    private static double HueToChannel(double p, double q, double t)
    {
        if (t < 0.0)
        {
            t++;
        }

        if (t > 1.0)
        {
            t--;
        }

        if (t < 1.0 / 6.0)
        {
            return p + ((q - p) * 6.0 * t);
        }

        if (t < 0.5)
        {
            return q;
        }

        if (t < 2.0 / 3.0)
        {
            return p + ((q - p) * ((2.0 / 3.0) - t) * 6.0);
        }

        return p;
    }
}