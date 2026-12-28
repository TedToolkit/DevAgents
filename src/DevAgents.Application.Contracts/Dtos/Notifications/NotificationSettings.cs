// -----------------------------------------------------------------------
// <copyright file="NotificationSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Application-local notification routing, anti-spam, digest, and channel settings.</summary>
public sealed record NotificationSettings(
    bool Enabled = false,
    NotificationEventCategory EnabledCategories = NotificationEventCategory.Default,
    NotificationPrivacyLevel PrivacyLevel = NotificationPrivacyLevel.Standard,
    bool SuppressWhenWindowFocused = true,
    int GracePeriodSeconds = 60,
    int CoalesceWindowSeconds = 30,
    EmailNotificationSettings? Email = null,
    NotificationQuietHoursSettings? QuietHours = null,
    NotificationDigestSettings? Digest = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<Guid, NotificationProjectOverrideMode>? ProjectOverrides = null)
{
    [JsonIgnore]
    public EmailNotificationSettings EffectiveEmail
    {
        get
        {
            return Email ?? new();
        }
    }

    [JsonIgnore]
    public NotificationQuietHoursSettings EffectiveQuietHours
    {
        get
        {
            return QuietHours ?? new();
        }
    }

    [JsonIgnore]
    public NotificationDigestSettings EffectiveDigest
    {
        get
        {
            return Digest ?? new();
        }
    }

    public bool Equals(NotificationSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (Enabled != other.Enabled
            || EnabledCategories != other.EnabledCategories
            || PrivacyLevel != other.PrivacyLevel
            || SuppressWhenWindowFocused != other.SuppressWhenWindowFocused
            || GracePeriodSeconds != other.GracePeriodSeconds
            || CoalesceWindowSeconds != other.CoalesceWindowSeconds
            || !Equals(EffectiveEmail, other.EffectiveEmail)
            || !Equals(EffectiveQuietHours, other.EffectiveQuietHours)
            || !Equals(EffectiveDigest, other.EffectiveDigest))
        {
            return false;
        }

        var left = ProjectOverrides;
        var right = other.ProjectOverrides;
        var leftCount = left?.Count ?? 0;
        var rightCount = right?.Count ?? 0;
        if (leftCount != rightCount)
        {
            return false;
        }

        if (leftCount == 0)
        {
            return true;
        }

        foreach (var pair in left!)
        {
            if (!right!.TryGetValue(pair.Key, out var value) || pair.Value != value)
            {
                return false;
            }
        }

        return true;
    }

    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Enabled);
        hash.Add(EnabledCategories);
        hash.Add(PrivacyLevel);
        hash.Add(SuppressWhenWindowFocused);
        hash.Add(GracePeriodSeconds);
        hash.Add(CoalesceWindowSeconds);
        hash.Add(EffectiveEmail);
        hash.Add(EffectiveQuietHours);
        hash.Add(EffectiveDigest);
        if (ProjectOverrides is { Count: > 0, })
        {
            foreach (var pair in ProjectOverrides.OrderBy(item => item.Key))
            {
                hash.Add(pair.Key);
                hash.Add(pair.Value);
            }
        }

        return hash.ToHashCode();
    }
}