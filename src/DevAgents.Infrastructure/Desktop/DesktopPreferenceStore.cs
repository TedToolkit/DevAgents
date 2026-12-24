// -----------------------------------------------------------------------
// <copyright file="DesktopPreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Desktop;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Desktop;

[Singleton<IDesktopPreferenceStore>]
public sealed class DesktopPreferenceStore(DesktopPreferenceStoreOptions options) : IDesktopPreferenceStore
{
    public DesktopPreference Read()
    {
        try
        {
            using var stream = File.OpenRead(options.Path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("closeToTray", out var closeToTray)
                || closeToTray.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new JsonException("The desktop preference is incomplete.");
            }

            if (root.TryGetProperty("shortcutOverrides", out var overrides) && overrides.ValueKind != JsonValueKind.Null)
            {
                if (overrides.ValueKind != JsonValueKind.Object)
                {
                    throw new JsonException("Shortcut overrides must be a JSON object.");
                }

                foreach (var property in overrides.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        throw new JsonException("Shortcut override values must be strings.");
                    }
                }
            }

            var preference = root.Deserialize(DesktopPreferenceJsonContext.Default.DesktopPreference)
                ?? throw new JsonException("Desktop preference is empty.");
            return Normalize(preference);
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

    public void Write(DesktopPreference preference)
    {
        ArgumentNullException.ThrowIfNull(preference);
        var normalized = Normalize(preference);
        var destination = Path.GetFullPath(options.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, normalized, DesktopPreferenceJsonContext.Default.DesktopPreference);
                stream.Flush(true);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static DesktopPreference Normalize(DesktopPreference preference)
    {
        if (preference.ShortcutOverrides is not { Count: > 0, })
        {
            return preference with { ShortcutOverrides = null, };
        }

        return preference with
        {
            ShortcutOverrides = new Dictionary<string, string>(preference.ShortcutOverrides, StringComparer.Ordinal),
        };
    }
}