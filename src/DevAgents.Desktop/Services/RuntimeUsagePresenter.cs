// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePresenter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class RuntimeUsagePresenter
{
    public static string FormatRuntimeName(RuntimeKind kind)
    {
        return kind switch
        {
            RuntimeKind.Codex => Localization.Agents.Codex,
            RuntimeKind.ClaudeCode => Localization.Agents.ClaudeCode,
            RuntimeKind.Gemini => Localization.Agents.Gemini,
            RuntimeKind.Antigravity => Localization.Agents.Antigravity,
            _ => kind.ToString(),
        };
    }

    public static string FormatConnectionLabel(RuntimeSnapshot snapshot)
    {
        return snapshot.Connection switch
        {
            RuntimeConnection.Unknown => snapshot.Runtime == RuntimeKind.Gemini
                ? Localization.Agents.CheckingGemini
                : Localization.Agents.CheckingCodex,
            RuntimeConnection.Connected => Localization.Agents.ConnectedPlan(snapshot.Plan ?? Localization.Agents.UnknownPlan),
            RuntimeConnection.SignInRequired => Localization.Agents.SignInRequired,
            RuntimeConnection.UnsupportedAuthentication => Localization.Agents.UnsupportedAuth,
            RuntimeConnection.MissingRuntime => Localization.Agents.RuntimeUnavailable,
            _ => Localization.Agents.ConnectionFailed,
        };
    }

    public static List<ConnectedAiItem> BuildConnectedAiItems(
        IReadOnlyList<RuntimeSnapshot> snapshots,
        RuntimePreference preference,
        IReadOnlySet<Guid> checkingProfiles,
        bool isCheckingCodex,
        bool isCheckingGemini,
        bool isRuntimeBusy)
    {
        var items = new List<ConnectedAiItem>(snapshots.Count);
        var profiles = preference.Profiles ?? [];
        foreach (var snapshot in snapshots)
        {
            var profile = snapshot.ProfileId is { } id
                ? profiles.FirstOrDefault(item => item.Id == id)
                : null;
            var isIsolated = profile is { IsDefaultProfile: false, };
            if (snapshot.Connection != RuntimeConnection.Connected && !snapshot.IsRegistered && !isIsolated)
            {
                continue;
            }

            var profileId = snapshot.ProfileId ?? profile?.Id ?? Guid.Empty;
            var defaultName = FormatRuntimeName(snapshot.Runtime);
            var subtitle = string.IsNullOrWhiteSpace(snapshot.Plan)
                ? defaultName
                : $"{defaultName} · {snapshot.Plan}";
            var displayName = string.IsNullOrWhiteSpace(snapshot.AccountName)
                ? defaultName
                : snapshot.AccountName.Trim();

            var isChecking = checkingProfiles.Contains(profileId)
                || snapshot.Connection == RuntimeConnection.Unknown
                || (snapshot.Runtime == RuntimeKind.Gemini ? isCheckingGemini : isCheckingCodex);
            var isConnected = snapshot.Connection == RuntimeConnection.Connected;
            items.Add(new(
                profileId,
                snapshot.Runtime,
                displayName,
                subtitle,
                FormatConnectionLabel(snapshot),
                isConnected,
                isChecking,
                !isRuntimeBusy && !isChecking));
        }

        return items;
    }

    public static List<RuntimeStatusItem> BuildStatusIndicators(IReadOnlyList<RuntimeSnapshot> snapshots)
    {
        var items = new List<RuntimeStatusItem>(snapshots.Count);
        foreach (var snapshot in snapshots.Where(item =>
            item.Connection == RuntimeConnection.Connected
            || (item.IsRegistered && item.Connection == RuntimeConnection.Unknown)))
        {
            if (snapshot.Connection != RuntimeConnection.Connected)
            {
                items.Add(new(
                    snapshot.Runtime,
                    IsConnected: false,
                    IsStale: false,
                    IsExhausted: false,
                    IsSplit: false,
                    PrimaryPercent: null,
                    SecondaryPercent: null,
                    ProfileId: snapshot.ProfileId,
                    IsLoading: true));
                continue;
            }

            var buckets = OrderBuckets(snapshot.Usage.Windows);
            if (buckets.Length <= 1)
            {
                items.Add(CreateStatusItem(snapshot, snapshot.Runtime, snapshot.Usage.Windows));
                continue;
            }

            foreach (var bucket in buckets)
            {
                var bucketWindows = bucket.ToArray();
                var iconRuntime = ResolveBucketBrandRuntime(snapshot.Runtime, bucket.Key, bucketWindows[0].Name);
                items.Add(CreateStatusItem(snapshot, iconRuntime, bucketWindows));
            }
        }

        return items;
    }

    public static List<RuntimeStatusGroup> BuildStatusGroups(IReadOnlyList<RuntimeStatusItem> indicators)
    {
        var groups = new List<RuntimeStatusGroup>();
        var groupedByProfile = new Dictionary<Guid, List<RuntimeStatusItem>>();
        foreach (var indicator in indicators)
        {
            if (indicator.ProfileId is { } id && id != Guid.Empty)
            {
                if (!groupedByProfile.TryGetValue(id, out var list))
                {
                    list = [];
                    groupedByProfile[id] = list;
                    groups.Add(new(list));
                }

                list.Add(indicator);
            }
            else
            {
                groups.Add(new([indicator,]));
            }
        }

        return groups;
    }

    public static List<RuntimeUsagePopupSection> BuildPopupSections(
        IReadOnlyList<RuntimeSnapshot> snapshots, in DateTimeOffset now)
    {
        var sections = new List<RuntimeUsagePopupSection>();
        foreach (var snapshot in snapshots.Where(item => item.Connection == RuntimeConnection.Connected))
        {
            var title = FormatRuntimeName(snapshot.Runtime);
            var accountParts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(snapshot.AccountName)
                && !string.Equals(snapshot.AccountName.Trim(), title, StringComparison.OrdinalIgnoreCase))
            {
                accountParts.Add(snapshot.AccountName.Trim());
            }

            if (!string.IsNullOrWhiteSpace(snapshot.Plan))
            {
                accountParts.Add(snapshot.Plan.Trim());
            }

            var accountSubtitle = accountParts.Count > 0 ? string.Join(" · ", accountParts) : null;
            if (snapshot.Usage.Windows.Count == 0)
            {
                sections.Add(new(snapshot.Runtime, title, accountSubtitle, [], Localization.Agents.NoUsageWindows));
                continue;
            }

            var buckets = OrderBuckets(snapshot.Usage.Windows);
            var isStale = snapshot.Usage.State == ObservationState.Stale;
            var isExhausted = snapshot.Usage.OrdinaryUsageAllowed is false;
            var groups = new List<RuntimeUsagePopupGroup>(buckets.Length);

            foreach (var bucket in buckets)
            {
                var firstWindowName = bucket.First().Name;
                var groupTitle = buckets.Length == 1
                    ? null
                    : FormatBucketTitle(bucket.Key, firstWindowName, title);
                var timestamp = now;
                var rows = bucket
                    .OrderByDescending(window => window.DurationMinutes ?? -1)
                    .Select(window => CreatePopupRow(window, timestamp, isStale, isExhausted))
                    .ToArray();
                groups.Add(new(groupTitle, rows));
            }

            sections.Add(new(snapshot.Runtime, title, accountSubtitle, groups, null));
        }

        return sections;
    }

    private static IGrouping<string, UsageWindow>[] OrderBuckets(IReadOnlyList<UsageWindow> windows)
    {
        return windows
            .GroupBy(window => window.Bucket, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Key.Contains("gemini", StringComparison.OrdinalIgnoreCase)
                || group.Key.Contains("codex", StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private static RuntimeStatusItem CreateStatusItem(
        RuntimeSnapshot snapshot, RuntimeKind iconRuntime, IReadOnlyList<UsageWindow> windows)
    {
        var layout = UsageRingLayout.FromBucketWindows(windows);
        return new(
            iconRuntime,
            IsConnected: true,
            IsStale: snapshot.Usage.State == ObservationState.Stale,
            IsExhausted: snapshot.Usage.OrdinaryUsageAllowed is false,
            IsSplit: layout.IsSplit,
            PrimaryPercent: layout.PrimaryPercent,
            SecondaryPercent: layout.SecondaryPercent,
            ProfileId: snapshot.ProfileId);
    }

    private static RuntimeKind ResolveBucketBrandRuntime(
        RuntimeKind fallback, string bucketKey, string firstWindowName)
    {
        var combined = $"{bucketKey} {firstWindowName}";
        if (combined.Contains("claude", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeKind.ClaudeCode;
        }

        if (combined.Contains("codex", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("gpt", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeKind.Codex;
        }

        return combined.Contains("gemini", StringComparison.OrdinalIgnoreCase)
            ? RuntimeKind.Gemini
            : fallback;
    }

    private static RuntimeUsagePopupRow CreatePopupRow(
        UsageWindow window, in DateTimeOffset now, bool isStale, bool isExhausted)
    {
        var remaining = UsageRingLayout.RemainingPercent(window.UsedPercent);
        var remainingText = remaining is { } value
            ? Localization.Agents.PercentLeft(
                Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture))
            : Localization.Common.Unknown;
        return new(
            FormatPopupWindowLabel(window),
            FormatResetDuration(window.ResetsAt, now),
            remainingText,
            remaining,
            isStale,
            isExhausted);
    }

    private static string FormatBucketTitle(string bucketKey, string firstName, string fallback)
    {
        var parenIndex = firstName.IndexOf(" (", StringComparison.Ordinal);
        if (parenIndex > 0)
        {
            return firstName[..parenIndex].Trim();
        }

        return string.IsNullOrWhiteSpace(bucketKey) ? fallback : bucketKey;
    }

    private static string FormatPopupWindowLabel(UsageWindow window)
    {
        return window.DurationMinutes switch
        {
            >= 7200 => Localization.Agents.WeeklyLimit,
            >= 240 and <= 360 => Localization.Agents.FiveHourLimit,
            >= 1200 and <= 1680 => Localization.Agents.DailyLimit,
            _ => window.Name,
        };
    }

    private static string? FormatResetDuration(DateTimeOffset? resetsAt, in DateTimeOffset now)
    {
        if (resetsAt is not { } target)
        {
            return null;
        }

        var remaining = target - now;
        if (remaining <= TimeSpan.Zero)
        {
            return null;
        }

        string formatted;
        if (remaining.TotalDays >= 1)
        {
            var days = (int)remaining.TotalDays;
            var hours = remaining.Hours;
            formatted = hours > 0 ? $"{days}d {hours}h" : $"{days}d";
        }
        else if (remaining.TotalHours >= 1)
        {
            var hours = (int)remaining.TotalHours;
            var minutes = remaining.Minutes;
            formatted = minutes > 0 ? $"{hours}h {minutes}m" : $"{hours}h";
        }
        else
        {
            formatted = $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))}m";
        }

        return Localization.Agents.ResetsIn(formatted);
    }
}