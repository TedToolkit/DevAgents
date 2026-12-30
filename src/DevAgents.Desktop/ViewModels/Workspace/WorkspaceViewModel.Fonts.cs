// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Fonts.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;
using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private bool _fontsLoaded;

    public AvaloniaList<string> FontOptions { get; } = [App.TextFont.Name, App.CodeFont.Name,];

    [ObservableProperty]
    public partial string? SelectedTextFont { get; set; } = App.TextFont.Name;

    [ObservableProperty]
    public partial string? SelectedCodeFont { get; set; } = App.CodeFont.Name;

    [RelayCommand]
    private async Task LoadFontsAsync()
    {
        if (_fontsLoaded)
        {
            return;
        }

        var fonts = FontManager.Current.SystemFonts;
        var names = await Task.Run(() => fonts.Select(family => family.Name).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToArray()).ConfigureAwait(true);
        FontOptions.AddRange(names.Except(FontOptions, StringComparer.OrdinalIgnoreCase).ToArray());
        _fontsLoaded = true;
    }

    private void ApplyFontSelections(AppearancePreference preference)
    {
        SelectedTextFont = SelectFont(preference.TextFont, App.TextFont);
        SelectedCodeFont = SelectFont(preference.CodeFont, App.CodeFont);
    }

    private string SelectFont(string? name, FontFamily fallback)
    {
        var selected = DesktopAppearanceApplier.ResolveFont(name, fallback).Name;
        if (!FontOptions.Contains(selected))
        {
            FontOptions.Add(selected);
        }

        return selected;
    }

    partial void OnSelectedTextFontChanged(string? value)
    {
        SaveFontSelections();
    }

    partial void OnSelectedCodeFontChanged(string? value)
    {
        SaveFontSelections();
    }

    [RelayCommand]
    private void ResetFonts()
    {
        _applyingAppearance = true;
        try
        {
            SelectedTextFont = App.TextFont.Name;
            SelectedCodeFont = App.CodeFont.Name;
        }
        finally
        {
            _applyingAppearance = false;
        }

        SaveFontSelections();
    }

    private void SaveFontSelections()
    {
        if (_applyingAppearance || SelectedTextFont is null || SelectedCodeFont is null)
        {
            return;
        }

        _appearanceSave = SaveAppearancePreferenceAsync(
            SelectedLanguage?.Value ?? _appearance.State.Preference.Language,
            SelectedTheme?.Value ?? _appearance.State.Preference.Theme,
            SelectedPalette, _customTheme);
    }
}