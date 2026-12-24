// -----------------------------------------------------------------------
// <copyright file="UpdatePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Updates;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Updates;

[Singleton<IUpdatePreferenceStore>]
public sealed class UpdatePreferenceStore(UpdateFeedOptions options) : IUpdatePreferenceStore
{
    private readonly string _path = Path.Combine(options.StateDirectory, "updates.json");

    public ApplicationUpdatePreference Read()
    {
        try
        {
            using var stream = File.OpenRead(_path);
            var preference = JsonSerializer.Deserialize(stream, UpdateJsonContext.Default.ApplicationUpdatePreference)
                ?? throw new JsonException("Update preference is empty.");
            if (!Enum.IsDefined(preference.Channel))
            {
                throw new JsonException("Update channel is invalid.");
            }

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

    public void Write(ApplicationUpdatePreference preference)
    {
        ArgumentNullException.ThrowIfNull(preference);
        if (!Enum.IsDefined(preference.Channel))
        {
            throw new JsonException("Update channel is invalid.");
        }

        var destination = Path.GetFullPath(_path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, preference, UpdateJsonContext.Default.ApplicationUpdatePreference);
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