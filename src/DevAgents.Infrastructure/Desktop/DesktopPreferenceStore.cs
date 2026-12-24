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

            return root.Deserialize(DesktopPreferenceJsonContext.Default.DesktopPreference)
                ?? throw new JsonException("Desktop preference is empty.");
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
        var destination = Path.GetFullPath(options.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, preference, DesktopPreferenceJsonContext.Default.DesktopPreference);
                stream.Flush(true);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}