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
            item.Connection == RuntimeConnection.Connected || item.IsRegistered))
        {
            if (snapshot.Connection == RuntimeConnection.Unknown)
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
                    IsLoading: true,
                    State: UsageIndicatorState.Normal));
                continue;
            }

            if (snapshot.Connection != RuntimeConnection.Connected)
            {
                var name = FormatRuntimeName(snapshot.Runtime);
                var status = FormatConnectionLabel(snapshot);
                items.Add(new(
                    snapshot.Runtime,
                    IsConnected: false,
                    IsStale: false,
                    IsExhausted: false,
                    IsSplit: false,
                    PrimaryPercent: null,
                    SecondaryPercent: null,
                    ProfileId: snapshot.ProfileId,
                    IsLoading: false,
                    State: UsageIndicatorState.Unavailable,
                    Tooltip: $"{name} · {status}"));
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
        foreach (var snapshot in snapshots.Where(item =>
            item.Connection == RuntimeConnection.Connected
            || (item.IsRegistered && item.Connection != RuntimeConnection.Unknown)))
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
            if (snapshot.Connection != RuntimeConnection.Connected)
            {
                var connectionLabel = FormatConnectionLabel(snapshot);
                sections.Add(new(
                    snapshot.Runtime,
                    title,
                    accountSubtitle,
                    [],
                    snapshot.Diagnostic ?? connectionLabel,
                    UsageIndicatorState.Unavailable,
                    connectionLabel));
                continue;
            }

            var canUseCredits = snapshot.Usage.Credits is { CanUseForOverage: true, };
            var isAnyExhausted = snapshot.Usage.OrdinaryUsageAllowed is false
                || snapshot.Usage.Windows.Any(window => UsageRingLayout.RemainingPercent(window.UsedPercent) is <= 0.05);
            var sectionState = ResolveIndicatorState(isAnyExhausted, canUseCredits);
            var statusBadge = sectionState switch
            {
                UsageIndicatorState.UsingCredits => Localization.Agents.UsingCredits,
                UsageIndicatorState.Exhausted => Localization.Agents.LimitReached,
                _ => null,
            };
            var popupCredits = BuildPopupCredits(snapshot.Usage.Credits, sectionState);

            if (snapshot.Usage.Windows.Count == 0)
            {
                sections.Add(new(
                    snapshot.Runtime,
                    title,
                    accountSubtitle,
                    [],
                    Localization.Agents.NoUsageWindows,
                    sectionState,
                    statusBadge,
                    popupCredits));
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
                    .Select(window => CreatePopupRow(window, timestamp, isStale, isExhausted, canUseCredits))
                    .ToArray();
                groups.Add(new(groupTitle, rows));
            }

            sections.Add(new(
                snapshot.Runtime,
                title,
                accountSubtitle,
                groups,
                null,
                sectionState,
                statusBadge,
                popupCredits));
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
        var isBucketExhausted = snapshot.Usage.OrdinaryUsageAllowed is false
            || windows.Any(window => UsageRingLayout.RemainingPercent(window.UsedPercent) is <= 0.05);
        var canUseCredits = snapshot.Usage.Credits is { CanUseForOverage: true, };
        var state = ResolveIndicatorState(isBucketExhausted, canUseCredits);

        return new(
            iconRuntime,
            IsConnected: true,
            IsStale: snapshot.Usage.State == ObservationState.Stale,
            IsExhausted: state == UsageIndicatorState.Exhausted,
            IsSplit: layout.IsSplit,
            PrimaryPercent: layout.PrimaryPercent,
            SecondaryPercent: layout.SecondaryPercent,
            ProfileId: snapshot.ProfileId,
            IsLoading: false,
            State: state,
            Tooltip: FormatStatusTooltip(iconRuntime, state, layout, snapshot.Usage.Credits));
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
        UsageWindow window, in DateTimeOffset now, bool isStale, bool isExhausted, bool canUseCredits)
    {
        var remaining = UsageRingLayout.RemainingPercent(window.UsedPercent);
        var rowExhausted = remaining is <= 0.05 || (remaining is null && isExhausted);
        var rowState = ResolveIndicatorState(rowExhausted, canUseCredits);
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
            rowState == UsageIndicatorState.Exhausted,
            rowState);
    }

    private static UsageIndicatorState ResolveIndicatorState(bool isExhausted, bool canUseCredits)
    {
        if (!isExhausted)
        {
            return UsageIndicatorState.Normal;
        }

        return canUseCredits ? UsageIndicatorState.UsingCredits : UsageIndicatorState.Exhausted;
    }

    private static RuntimeUsagePopupCredits? BuildPopupCredits(
        RuntimeCredits? credits, UsageIndicatorState sectionState)
    {
        if (credits is null)
        {
            return null;
        }

        var balanceLabel = FormatCreditsBalance(credits);
        string? statusLabel = null;
        if (sectionState == UsageIndicatorState.UsingCredits)
        {
            statusLabel = Localization.Agents.UsingCredits;
        }
        else if (credits.OverageEnabled is false && credits.HasAvailableCredits)
        {
            statusLabel = Localization.Agents.CreditsOverageOff;
        }

        return new(
            Localization.Agents.Credits,
            statusLabel,
            balanceLabel,
            sectionState == UsageIndicatorState.UsingCredits);
    }

    private static string FormatCreditsBalance(RuntimeCredits credits)
    {
        if (credits.IsUnlimited)
        {
            return Localization.Agents.CreditsUnlimited;
        }

        if (credits.RemainingBalance is { } balance)
        {
            return balance <= 0m
                ? Localization.Agents.CreditsExhausted
                : Localization.Agents.CreditsLeft(balance.ToString("0.##", CultureInfo.CurrentCulture));
        }

        return credits.HasCredits ? Localization.Common.Available : Localization.Agents.CreditsExhausted;
    }

    private static string FormatStatusTooltip(
        RuntimeKind runtime, UsageIndicatorState state, UsageRingLayout layout, RuntimeCredits? credits)
    {
        var name = FormatRuntimeName(runtime);
        if (state == UsageIndicatorState.UsingCredits && credits is not null)
        {
            return Localization.Agents.CreditsBalanceTooltip(name, FormatCreditsBalance(credits));
        }

        if (state == UsageIndicatorState.Exhausted)
        {
            return $"{name} · {Localization.Agents.LimitReached}";
        }

        if (layout.PrimaryPercent is { } primary)
        {
            var primaryText = Localization.Agents.PercentLeft(
                Math.Round(primary, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture));
            if (layout.IsSplit && layout.SecondaryPercent is { } secondary)
            {
                var secondaryText = Localization.Agents.PercentLeft(
                    Math.Round(secondary, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture));
                return $"{name} · {primaryText} / {secondaryText}";
            }

            return $"{name} · {primaryText}";
        }

        return name;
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