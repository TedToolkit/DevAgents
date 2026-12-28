// -----------------------------------------------------------------------
// <copyright file="AppearancePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Persistence;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Appearance;

[Singleton<IAppearancePreferenceStore>]
public sealed class AppearancePreferenceStore(AppearancePreferenceStoreOptions options) : IAppearancePreferenceStore
{
    public AppearancePreference Read()
    {
        // Open the file directly so access errors are not mistaken for a missing first-run preference.
        try
        {
            using var stream = File.OpenRead(options.Path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("language", out _)
                || !root.TryGetProperty("theme", out _))
            {
                throw new JsonException("The appearance preference is incomplete.");
            }

            var preference = root.Deserialize(AppearancePreferenceJsonContext.Default.AppearancePreference)
                ?? throw new JsonException("Appearance preference is empty.");
            Validate(preference);
            return preference;
        }
        catch (FileNotFoundException)
        {
            return new();
        }
        catch (DirectoryNotFoundException)
        {
            return new();
        }
    }

    public void Write(AppearancePreference preference)
    {
        ArgumentNullException.ThrowIfNull(preference);
        Validate(preference);
        AtomicJsonFile.Write(options.Path, preference, AppearancePreferenceJsonContext.Default.AppearancePreference);
    }

    private static void Validate(AppearancePreference preference)
    {
        if (Enum.IsDefined(preference.Language)
            && Enum.IsDefined(preference.Theme)
            && Enum.IsDefined(preference.Palette)
            && CustomThemePalette.IsValid(preference.CustomTheme))
        {
            return;
        }

        throw new JsonException("The appearance preference is invalid.");
    }
}