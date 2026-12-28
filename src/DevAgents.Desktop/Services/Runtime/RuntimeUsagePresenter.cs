// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePresenter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
            RuntimeKind.Acp => Localization.Agents.Acp,
            _ => kind.ToString(),
        };
    }

    public static string FormatPoolName(RuntimeKind runtime, RuntimeQuotaPool pool)
    {
        var name = FormatRuntimeName(runtime);
        return pool == RuntimeQuotaPool.ClaudeAndGpt ? $"{name} · Claude / GPT" : name;
    }

    public static string FormatConnectionLabel(RuntimeSnapshot snapshot)
    {
        return snapshot.Connection switch
        {
            RuntimeConnection.Unknown => snapshot.Runtime switch
            {
                RuntimeKind.Gemini => Localization.Agents.CheckingGemini,
                RuntimeKind.Acp => Localization.Agents.CheckingAcp,
                _ => Localization.Agents.CheckingCodex,
            },
            RuntimeConnection.Connected => snapshot.BillingMode == RuntimeBillingMode.UserManaged
                ? Localization.Agents.ConnectedPlan(snapshot.Plan ?? Localization.Agents.UserManagedBadge)
                : Localization.Agents.ConnectedPlan(snapshot.Plan ?? Localization.Agents.UnknownPlan),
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
            var billingMode = profile?.BillingMode ?? snapshot.BillingMode;
            var defaultName = FormatRuntimeName(snapshot.Runtime);
            var subtitle = FormatAiSubtitle(billingMode, defaultName, snapshot.Plan);
            var displayName = FormatAiDisplayName(profile?.DisplayName, snapshot.AccountName, defaultName);

            var isChecking = checkingProfiles.Contains(profileId)
                || snapshot.Connection == RuntimeConnection.Unknown
                || (snapshot.Runtime == RuntimeKind.Gemini && isCheckingGemini)
                || (snapshot.Runtime == RuntimeKind.Codex && isCheckingCodex);
            var isConnected = snapshot.Connection == RuntimeConnection.Connected;
            var allowCreditsOverage = profile?.AllowCreditsOverage ?? preference.AllowCreditsOverage;
            items.Add(new(
                profileId,
                snapshot.Runtime,
                displayName,
                subtitle,
                FormatConnectionLabel(snapshot),
                isConnected,
                isChecking,
                !isRuntimeBusy && !isChecking,
                allowCreditsOverage,
                billingMode));
        }

        return items;
    }

    private static bool IsPriorityTarget(RuntimeSnapshot snapshot, RuntimePreference? preference)
    {
        return preference?.Priority?.Temporary is { } window
            ? snapshot.ProfileId == window.ProfileId
            : preference?.Priority?.PreferredProvider == snapshot.Runtime;
    }

    public static List<RuntimeStatusItem> BuildStatusIndicators(
        IReadOnlyList<RuntimeSnapshot> snapshots, bool allowCreditsOverage = false, RuntimePreference? preference = null)
    {
        var items = new List<RuntimeStatusItem>(snapshots.Count);
        foreach (var snapshot in snapshots.Where(item =>
            item.Connection == RuntimeConnection.Connected || item.IsRegistered))
        {
            var effectiveOverage = ResolveAllowCreditsOverage(snapshot, preference, allowCreditsOverage);
            var preferred = IsPriorityTarget(snapshot, preference);
            if (snapshot.Connection == RuntimeConnection.Unknown)
            {
                items.Add(CreateInactiveStatusItem(snapshot, isLoading: true) with { IsPreferred = preferred, });
                continue;
            }

            if (snapshot.Connection != RuntimeConnection.Connected)
            {
                items.Add(CreateInactiveStatusItem(snapshot, isLoading: false) with { IsPreferred = preferred, });
                continue;
            }

            var buckets = OrderBuckets(snapshot.Usage.Windows);
            if (buckets.Length <= 1)
            {
                items.Add(CreateStatusItem(snapshot, snapshot.Usage.Windows, isMultiBucket: false, effectiveOverage)
                    with { IsPreferred = preferred, });
                continue;
            }

            foreach (var bucket in buckets)
            {
                var bucketWindows = bucket.ToArray();
                items.Add(CreateStatusItem(snapshot, bucketWindows, isMultiBucket: true, effectiveOverage)
                    with { IsPreferred = preferred, });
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
        IReadOnlyList<RuntimeSnapshot> snapshots, in DateTimeOffset now, bool allowCreditsOverage = false,
        RuntimePreference? preference = null)
    {
        var sections = new List<RuntimeUsagePopupSection>();
        foreach (var snapshot in snapshots.Where(item =>
            item.Connection == RuntimeConnection.Connected
            || (item.IsRegistered && item.Connection != RuntimeConnection.Unknown)))
        {
            var effectiveOverage = ResolveAllowCreditsOverage(snapshot, preference, allowCreditsOverage);
            var title = FormatRuntimeName(snapshot.Runtime);
            var accountSubtitle = BuildAccountSubtitle(snapshot, title);
            var preferred = preference?.Priority?.PreferredProvider == snapshot.Runtime;
            var highlighted = IsPriorityTarget(snapshot, preference);
            if (snapshot.Connection != RuntimeConnection.Connected)
            {
                var connectionLabel = FormatConnectionLabel(snapshot);
                var canReconnect = snapshot.ProfileId is { } id && id != Guid.Empty
                    && snapshot.Connection is RuntimeConnection.SignInRequired or RuntimeConnection.Failed;
                sections.Add(new(
                    snapshot.Runtime,
                    title,
                    accountSubtitle,
                    [],
                    snapshot.Diagnostic ?? connectionLabel,
                    UsageIndicatorState.Unavailable,
                    connectionLabel,
                    ProfileId: snapshot.ProfileId,
                    CanReconnect: canReconnect,
                    IsPreferred: preferred,
                    IsHighlighted: highlighted));
                continue;
            }

            var popupCredits = BuildPopupCredits(snapshot.Usage.Credits, effectiveOverage);

            if (snapshot.Usage.Windows.Count == 0)
            {
                if (!snapshot.EffectiveCapabilities.SupportsQuotaTelemetry)
                {
                    sections.Add(new(
                        snapshot.Runtime,
                        snapshot.AccountName ?? title,
                        accountSubtitle,
                        [],
                        Localization.Agents.UserManagedNoQuota,
                        UsageIndicatorState.Normal,
                        Localization.Agents.UserManagedBadge,
                        ProfileId: snapshot.ProfileId,
                        IsPreferred: preferred,
                        IsHighlighted: highlighted));
                    continue;
                }

                var emptyState = ResolveUsageState(
                    snapshot.Usage, snapshot.Usage.Windows, isMultiBucket: false, effectiveOverage);
                sections.Add(new(
                    snapshot.Runtime,
                    title,
                    accountSubtitle,
                    [],
                    Localization.Agents.NoUsageWindows,
                    emptyState,
                    FormatStatusBadge(emptyState, includeNormal: false),
                    popupCredits,
                    ProfileId: snapshot.ProfileId,
                    IsPreferred: preferred,
                    IsHighlighted: highlighted));
                continue;
            }

            var buckets = OrderBuckets(snapshot.Usage.Windows);
            var isMultiBucket = buckets.Length > 1;
            var bucketStates = buckets
                .Select(bucket => ResolveUsageState(snapshot.Usage, bucket.ToArray(), isMultiBucket, effectiveOverage))
                .ToArray();
            var groups = BuildPopupGroups(snapshot, buckets, bucketStates, title, now);
            var sectionState = isMultiBucket ? UsageIndicatorState.Normal : bucketStates[0];
            var statusBadge = isMultiBucket ? null : FormatStatusBadge(sectionState, includeNormal: false);

            sections.Add(new(
                snapshot.Runtime,
                title,
                accountSubtitle,
                groups,
                null,
                sectionState,
                statusBadge,
                popupCredits,
                ProfileId: snapshot.ProfileId,
                IsPreferred: preferred,
                IsHighlighted: highlighted));
        }

        return sections;
    }

    private static bool ResolveAllowCreditsOverage(
        RuntimeSnapshot snapshot, RuntimePreference? preference, bool fallbackAllowCreditsOverage)
    {
        if (preference is null)
        {
            return fallbackAllowCreditsOverage;
        }

        var profile = snapshot.ProfileId is { } id
            ? preference.Profiles?.FirstOrDefault(item => item.Id == id)
            : null;
        return profile?.AllowCreditsOverage ?? preference.AllowCreditsOverage;
    }

    private static RuntimeStatusItem CreateInactiveStatusItem(RuntimeSnapshot snapshot, bool isLoading)
    {
        var state = isLoading ? UsageIndicatorState.Normal : UsageIndicatorState.Unavailable;
        var tooltip = isLoading
            ? null
            : $"{FormatRuntimeName(snapshot.Runtime)} · {FormatConnectionLabel(snapshot)}";
        return new(
            snapshot.Runtime,
            IsConnected: false,
            IsStale: false,
            IsSplit: false,
            PrimaryPercent: null,
            SecondaryPercent: null,
            ProfileId: snapshot.ProfileId,
            IsLoading: isLoading,
            State: state,
            Tooltip: tooltip);
    }

    private static string? BuildAccountSubtitle(RuntimeSnapshot snapshot, string title)
    {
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

        return accountParts.Count > 0 ? string.Join(" · ", accountParts) : null;
    }

    private static List<RuntimeUsagePopupGroup> BuildPopupGroups(
        RuntimeSnapshot snapshot,
        IGrouping<string, UsageWindow>[] buckets,
        UsageIndicatorState[] bucketStates,
        string fallbackTitle,
        in DateTimeOffset now)
    {
        var isMultiBucket = buckets.Length > 1;
        var isStale = snapshot.Usage.State == ObservationState.Stale;
        var showGroupBadges = isMultiBucket && bucketStates.Any(state => state != UsageIndicatorState.Normal);
        var groups = new List<RuntimeUsagePopupGroup>(buckets.Length);

        for (var i = 0; i < buckets.Length; i++)
        {
            var bucket = buckets[i];
            var firstWindow = bucket.First();
            var groupTitle = isMultiBucket ? FormatBucketTitle(bucket.Key, firstWindow.Name, fallbackTitle) : null;
            var timestamp = now;
            var rows = bucket
                .OrderByDescending(window => window.DurationMinutes ?? -1)
                .Select(window => CreatePopupRow(window, timestamp, isStale, snapshot))
                .ToArray();
            var bucketState = bucketStates[i];
            var pool = ResolvePool(snapshot.Runtime, firstWindow);
            var groupBadge = showGroupBadges ? FormatStatusBadge(bucketState, includeNormal: true) : null;
            groups.Add(new(groupTitle, rows, isMultiBucket ? snapshot.Runtime : null, bucketState, groupBadge, pool));
        }

        return groups;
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
        RuntimeSnapshot snapshot,
        IReadOnlyList<UsageWindow> windows,
        bool isMultiBucket,
        bool allowCreditsOverage)
    {
        if (!snapshot.EffectiveCapabilities.SupportsQuotaTelemetry)
        {
            var name = !string.IsNullOrWhiteSpace(snapshot.AccountName)
                ? snapshot.AccountName.Trim()
                : FormatRuntimeName(snapshot.Runtime);
            return new(
                snapshot.Runtime,
                IsConnected: true,
                IsStale: false,
                IsSplit: false,
                PrimaryPercent: null,
                SecondaryPercent: null,
                ProfileId: snapshot.ProfileId,
                IsLoading: false,
                State: UsageIndicatorState.Normal,
                Tooltip: $"{name} · {Localization.Agents.UserManagedBadge}");
        }

        var layout = UsageRingLayout.FromBucketWindows(windows);
        var state = ResolveUsageState(snapshot.Usage, windows, isMultiBucket, allowCreditsOverage);
        var pool = ResolvePool(snapshot.Runtime, windows.Count == 0 ? null : windows[0]);

        return new(
            snapshot.Runtime,
            IsConnected: true,
            IsStale: snapshot.Usage.State == ObservationState.Stale,
            IsSplit: layout.IsSplit,
            PrimaryPercent: layout.PrimaryPercent,
            SecondaryPercent: layout.SecondaryPercent,
            ProfileId: snapshot.ProfileId,
            IsLoading: false,
            State: state,
            Tooltip: FormatStatusTooltip(FormatPoolName(snapshot.Runtime, pool), state, layout, snapshot.Usage.Credits),
            Pool: pool);
    }

    private static RuntimeQuotaPool ResolvePool(RuntimeKind runtime, UsageWindow? window)
    {
        if (runtime is not (RuntimeKind.Gemini or RuntimeKind.Antigravity) || window is null)
        {
            return RuntimeQuotaPool.Default;
        }

        var pool = RuntimeUsage.PoolForBucket(window.Bucket);
        return pool == RuntimeQuotaPool.Default ? RuntimeUsage.PoolForBucket(window.Name) : pool;
    }

    private static RuntimeUsagePopupRow CreatePopupRow(
        UsageWindow window, in DateTimeOffset now, bool isStale, RuntimeSnapshot snapshot)
    {
        var remaining = UsageRingLayout.RemainingPercent(window.UsedPercent);
        var remainingText = remaining is { } value
            ? Localization.Agents.PercentLeft(
                Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture))
            : Localization.Common.Unknown;
        var pin = snapshot is { ProfileId: { } id, Usage.State: ObservationState.Current, Usage.OrdinaryUsageAllowed: true, }
            && !snapshot.Usage.LimitedPools.Contains(RuntimeUsage.PoolForBucket(window.Bucket))
            && remaining > 0 && window.ResetsAt is { } reset && reset > now
            ? new PreferredUsageWindow(id, window.Bucket, window.Name, reset)
            : null;
        return new(
            FormatPopupWindowLabel(window),
            FormatResetDuration(window.ResetsAt, now),
            remainingText,
            remaining,
            isStale,
            pin);
    }

    private static UsageIndicatorState ResolveUsageState(
        RuntimeUsage usage, IReadOnlyList<UsageWindow> windows, bool isMultiBucket, bool allowCreditsOverage)
    {
        var windowDepleted = windows.Any(window => UsageRingLayout.RemainingPercent(window.UsedPercent) is <= 0.05);
        var allowAccountFallback = !isMultiBucket || windows.All(window => window.UsedPercent is null);
        var isExhausted = windowDepleted || (allowAccountFallback && usage.OrdinaryUsageAllowed is false)
            || windows.Any(window => usage.LimitedPools.Contains(RuntimeUsage.PoolForBucket(window.Bucket)));
        if (!isExhausted)
        {
            return UsageIndicatorState.Normal;
        }

        return allowCreditsOverage && usage.Credits is { CanUseForOverage: true, }
            ? UsageIndicatorState.UsingCredits
            : UsageIndicatorState.Exhausted;
    }

    private static string? FormatStatusBadge(UsageIndicatorState state, bool includeNormal)
    {
        return state switch
        {
            UsageIndicatorState.UsingCredits => Localization.Agents.UsingCredits,
            UsageIndicatorState.Exhausted => Localization.Agents.LimitReached,
            UsageIndicatorState.Normal when includeNormal => Localization.Common.Available,
            _ => null,
        };
    }

    private static RuntimeUsagePopupCredits? BuildPopupCredits(RuntimeCredits? credits, bool allowCreditsOverage)
    {
        if (credits is not { HasAvailableCredits: true, })
        {
            return null;
        }

        var statusLabel = !allowCreditsOverage || credits.OverageEnabled is false
            ? Localization.Agents.CreditsOverageOff
            : null;
        return new(Localization.Agents.Credits, statusLabel, FormatCreditsBalance(credits));
    }

    private static string FormatCreditsBalance(RuntimeCredits credits)
    {
        if (credits.IsUnlimited)
        {
            return Localization.Agents.CreditsUnlimited;
        }

        if (credits.RemainingBalance is { } balance)
        {
            return Localization.Agents.CreditsLeft(balance.ToString("0.##", CultureInfo.CurrentCulture));
        }

        return Localization.Common.Available;
    }

    private static string FormatStatusTooltip(
        string name, UsageIndicatorState state, UsageRingLayout layout, RuntimeCredits? credits)
    {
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

    internal static string? FormatResetDuration(DateTimeOffset? resetsAt, in DateTimeOffset now)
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

    private static string FormatAiSubtitle(RuntimeBillingMode billingMode, string defaultName, string? plan)
    {
        if (billingMode == RuntimeBillingMode.UserManaged)
        {
            return $"{Localization.Agents.ExternalAgent} · {Localization.Agents.UserManagedBadge}";
        }

        return string.IsNullOrWhiteSpace(plan)
            ? defaultName
            : $"{defaultName} · {plan}";
    }

    private static string FormatAiDisplayName(string? profileDisplayName, string? accountName, string defaultName)
    {
        if (!string.IsNullOrWhiteSpace(profileDisplayName))
        {
            return profileDisplayName.Trim();
        }

        return !string.IsNullOrWhiteSpace(accountName)
            ? accountName.Trim()
            : defaultName;
    }
}