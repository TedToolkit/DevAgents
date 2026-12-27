// -----------------------------------------------------------------------
// <copyright file="RuntimeDispatchPolicy.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Runtimes;

public static class RuntimeDispatchPolicy
{
    public static string? Evaluate(
        RuntimeSnapshot snapshot, RuntimePreference preference, bool isInteractive, string? preferenceError = null,
        RuntimeAccountProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(preference);
        if (preferenceError is not null)
        {
            return preferenceError;
        }

        var resolvedProfile = profile ?? ResolveProfile(snapshot, preference);
        var billingMode = resolvedProfile?.BillingMode ?? snapshot.BillingMode;

        if (snapshot.Connection != RuntimeConnection.Connected || string.IsNullOrWhiteSpace(snapshot.AccountKey))
        {
            return snapshot.Diagnostic ?? FormatMissingConnectionDiagnostic(snapshot.Runtime, billingMode);
        }

        if (billingMode == RuntimeBillingMode.UserManaged)
        {
            if (resolvedProfile is not { UserManagedBillingAcknowledged: true, })
            {
                return "User-managed external runtime requires explicit billing and authentication acknowledgment.";
            }

            if (preference.Runtime != snapshot.Runtime)
            {
                return "The selected runtime is unavailable.";
            }

            var externalSelectionError = ValidateSelection(snapshot, preference);
            if (externalSelectionError is not null)
            {
                return externalSelectionError;
            }

            if (snapshot.EffectiveCapabilities.SupportsNativeMcp && !snapshot.PassengerAvailable)
            {
                return "Passenger is required for engineering execution.";
            }

            if (!snapshot.EffectiveCapabilities.SupportsQuotaTelemetry)
            {
                return null;
            }
        }

        if (!snapshot.PassengerAvailable)
        {
            return "Passenger is required for engineering execution.";
        }

        if (preference.Runtime != snapshot.Runtime)
        {
            return "The selected runtime is unavailable.";
        }

        var selectionError = ValidateSelection(snapshot, preference);
        if (selectionError is not null)
        {
            return selectionError;
        }

        var canUseCredits = preference.AllowCreditsOverage && snapshot.Usage.Credits is { CanUseForOverage: true, };
        var current = snapshot.Usage.State == ObservationState.Current;
        if (snapshot.Usage.OrdinaryUsageAllowed is false)
        {
            if (canUseCredits)
            {
                return !isInteractive && !current
                    ? "Current subscription usage is required for automatic execution."
                    : null;
            }

            return snapshot.Usage.Credits is { CanUseForOverage: true, }
                ? $"{snapshot.Runtime} included usage is exhausted. "
                    + "Enable Credits overage in Settings -> AI, switch runtime, or wait for confirmed recovery."
                : $"{snapshot.Runtime} included usage is exhausted. "
                    + "Switch runtime in Settings -> AI or wait for confirmed recovery.";
        }

        if (!isInteractive && !(current && snapshot.Usage.OrdinaryUsageAllowed is true))
        {
            return "Current subscription usage is required for automatic execution.";
        }

        if (snapshot.Usage.OrdinaryUsageAllowed is true && current)
        {
            return null;
        }

        return snapshot.Usage.PaidFallbackExcluded || canUseCredits
            ? null
            : $"Included-only execution cannot be established. Check the {snapshot.Runtime} account's paid-credit settings.";
    }

    private static string FormatMissingConnectionDiagnostic(RuntimeKind runtime, RuntimeBillingMode billingMode)
    {
        if (billingMode == RuntimeBillingMode.UserManaged)
        {
            return $"A verified {runtime} external runtime configuration is required.";
        }

        return runtime == RuntimeKind.Codex
            ? "A verified ChatGPT subscription is required."
            : $"A verified {runtime} subscription is required.";
    }

    private static RuntimeAccountProfile? ResolveProfile(RuntimeSnapshot snapshot, RuntimePreference preference)
    {
        var profileId = snapshot.ProfileId ?? preference.SelectedProfileId;
        return profileId is { } id
            ? preference.Profiles?.FirstOrDefault(item => item.Id == id)
            : null;
    }

    public static RuntimePreference NormalizePreference(RuntimeSnapshot snapshot, RuntimePreference preference)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(preference);
        if (string.IsNullOrWhiteSpace(preference.ModelId) || snapshot.Models.Count == 0
            || snapshot.Models.Any(item => item.Id == preference.ModelId))
        {
            return preference;
        }

        foreach (var model in snapshot.Models)
        {
            foreach (var effort in model.ReasoningEfforts)
            {
                if (string.Equals(preference.ModelId, $"{model.Id}-{effort}", StringComparison.OrdinalIgnoreCase))
                {
                    return preference with
                    {
                        ModelId = model.Id,
                        ReasoningEffort = preference.ReasoningEffort ?? effort,
                    };
                }
            }
        }

        return preference;
    }

    private static string? ValidateSelection(RuntimeSnapshot snapshot, RuntimePreference preference)
    {
        preference = NormalizePreference(snapshot, preference);
        if (preference.ModelId is null && preference.ReasoningEffort is null)
        {
            return null;
        }

        if (snapshot.CatalogState != ObservationState.Current)
        {
            return "The saved model or reasoning effort cannot be verified against the current catalog.";
        }

        var model = preference.ModelId is null
            ? snapshot.Models.FirstOrDefault(item => item.IsDefault)
            : snapshot.Models.FirstOrDefault(item => item.Id == preference.ModelId);
        if (model is null)
        {
            return "The saved model is unavailable. Choose an available model or Runtime default.";
        }

        return preference.ReasoningEffort is not null
            && !model.ReasoningEfforts.Contains(preference.ReasoningEffort, StringComparer.Ordinal)
            ? "The saved reasoning effort is unavailable for the selected model."
            : null;
    }
}