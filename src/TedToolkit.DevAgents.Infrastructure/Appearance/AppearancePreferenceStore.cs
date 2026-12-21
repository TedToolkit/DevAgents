// -----------------------------------------------------------------------
// <copyright file="AppearancePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Appearance;
using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Infrastructure.Appearance;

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
        var destination = Path.GetFullPath(options.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, preference, AppearancePreferenceJsonContext.Default.AppearancePreference);
                stream.Flush(true);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void Validate(AppearancePreference preference)
    {
        if (Enum.IsDefined(preference.Language) && Enum.IsDefined(preference.Theme))
        {
            return;
        }

        throw new JsonException("The appearance preference is invalid.");
    }
}