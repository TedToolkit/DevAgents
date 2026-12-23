// -----------------------------------------------------------------------
// <copyright file="RuntimePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Agents;

[Singleton<IRuntimePreferenceStore>]
public sealed class RuntimePreferenceStore(RuntimePreferenceStoreOptions options) : IRuntimePreferenceStore
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };

    public RuntimePreference Read()
    {
        // Open the file directly so access errors are not mistaken for a missing first-run preference.
        try
        {
            using var stream = File.OpenRead(options.Path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("runtime", out _)
                || !root.TryGetProperty("modelId", out _) || !root.TryGetProperty("reasoningEffort", out _))
            {
                throw new JsonException("The runtime preference is incomplete.");
            }

            var preference = root.Deserialize<RuntimePreference>(_jsonOptions)
                ?? throw new JsonException("Runtime preference is empty.");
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

    public void Write(RuntimePreference preference)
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
                JsonSerializer.Serialize(stream, preference, _jsonOptions);
                stream.Flush(true);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public IReadOnlyList<RuntimeAccountProfile> ReadKnownProfiles()
    {
        try
        {
            var path = KnownProfilesPath();
            if (!File.Exists(path))
            {
                return [];
            }

            using var stream = File.OpenRead(path);
            var profiles = JsonSerializer.Deserialize<RuntimeAccountProfile[]>(stream, _jsonOptions);
            return profiles is null
                ? []
                : profiles
                    .Where(profile => profile.Id != Guid.Empty
                        && Enum.IsDefined(profile.Runtime)
                        && !string.IsNullOrWhiteSpace(profile.DisplayName))
                    .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    public void WriteKnownProfiles(IReadOnlyList<RuntimeAccountProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        try
        {
            var destination = KnownProfilesPath();
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, profiles, _jsonOptions);
                    stream.Flush(true);
                }

                File.Move(temporary, destination, true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cache write.
        }
    }

    private static void Validate(RuntimePreference preference)
    {
        if (Enum.IsDefined(preference.Runtime)
            && (preference.ModelId is null || !string.IsNullOrWhiteSpace(preference.ModelId))
            && (preference.ReasoningEffort is null || !string.IsNullOrWhiteSpace(preference.ReasoningEffort))
            && preference.UsageRefreshIntervalSeconds is null or >= 0
            && preference.DisplayNames?.All(
                pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value)) != false
            && preference.Profiles?.All(
                profile => profile.Id != Guid.Empty
                    && Enum.IsDefined(profile.Runtime)
                    && !string.IsNullOrWhiteSpace(profile.DisplayName)) != false)
        {
            return;
        }

        throw new JsonException("The runtime preference is invalid.");
    }

    private string KnownProfilesPath()
    {
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.Path))!, "runtime-profiles-cache.json");
    }
}