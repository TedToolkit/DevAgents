// -----------------------------------------------------------------------
// <copyright file="NotificationSettingsStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;
using DevAgents.Infrastructure.Persistence;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Notifications;

[Singleton<INotificationSettingsStore>]
public sealed class NotificationSettingsStore(NotificationSettingsStoreOptions options) : INotificationSettingsStore
{
    public NotificationSettings Read()
    {
        try
        {
            using var stream = File.OpenRead(options.Path);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Notification settings must be a JSON object.");
            }

            return document.RootElement.Deserialize(NotificationSettingsJsonContext.Default.NotificationSettings)
                ?? throw new JsonException("Notification settings are empty.");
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

    public void Write(NotificationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AtomicJsonFile.Write(options.Path, settings, NotificationSettingsJsonContext.Default.NotificationSettings);
    }
}