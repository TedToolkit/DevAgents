// -----------------------------------------------------------------------
// <copyright file="UpdateStateStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Updates;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Updates;

[Singleton<IUpdateStateStore>]
public sealed class UpdateStateStore(UpdateFeedOptions options) : IUpdateStateStore
{
    private readonly string _path = Path.Combine(options.StateDirectory, "updates-state.json");

    private readonly object _sync = new();

    public UpdatePersistedState Read()
    {
        lock (_sync)
        {
            return ReadUnlocked();
        }
    }

    public void Write(UpdatePersistedState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_sync)
        {
            WriteUnlocked(state);
        }
    }

    public void RecordNotInstalled(string reason)
    {
        lock (_sync)
        {
            UpdatePersistedState current;
            try
            {
                current = ReadUnlocked();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                current = new();
            }

            WriteUnlocked(current with
            {
                NotInstalledReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            });
        }
    }

    private UpdatePersistedState ReadUnlocked()
    {
        try
        {
            using var stream = File.OpenRead(_path);
            return JsonSerializer.Deserialize(stream, UpdateJsonContext.Default.UpdatePersistedState) ?? new();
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

    private void WriteUnlocked(UpdatePersistedState state)
    {
        var destination = Path.GetFullPath(_path);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, state, UpdateJsonContext.Default.UpdatePersistedState);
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