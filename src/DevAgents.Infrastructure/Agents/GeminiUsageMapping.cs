// -----------------------------------------------------------------------
// <copyright file="GeminiUsageMapping.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Agents;

internal static class GeminiUsageMapping
{
    internal sealed record GeminiAuthState(bool IsMetered, bool HasOAuthSession, string? AccountEmail, string? AuthType);

    internal sealed record AgyUsageSnapshot(RuntimeUsage Usage, string? Plan);

    public static GeminiAuthState ReadAuthState(string configDirectory)
    {
        var selectedType = TryReadJsonFile(
            Path.Combine(configDirectory, "settings.json"),
            root => ReadString(root, "selectedAuthType")
                ?? (TryProperty(root, "security", out var security) && TryProperty(security, "auth", out var auth)
                    ? ReadString(auth, "selectedType")
                    : null),
            default(string?));
        var isMetered = IsMeteredAuthType(selectedType)
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY"))
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GOOGLE_API_KEY"));

        var accountEmail = TryReadJsonFile(
            Path.Combine(configDirectory, "google_accounts.json"),
            root => ReadString(root, "active"),
            default(string?));
        var hasOAuthCreds = TryReadJsonFile(
            Path.Combine(configDirectory, "oauth_creds.json"),
            root => root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Any(),
            false);
        var isOAuthSelected = string.IsNullOrWhiteSpace(selectedType)
            || selectedType.Contains("oauth", StringComparison.OrdinalIgnoreCase);

        var hasOAuth = !isMetered && isOAuthSelected && (hasOAuthCreds || !string.IsNullOrWhiteSpace(accountEmail));
        return new(isMetered, hasOAuth, accountEmail, selectedType);
    }

    public static bool IsAgyMeteredProviderConfigured(string configDirectory)
    {
        return TryReadJsonFile(
            AgySettingsPath(configDirectory),
            root => string.Equals(ReadString(root, "modelProvider"), "gemini", StringComparison.OrdinalIgnoreCase),
            false);
    }

    public static bool IsAgyG1CreditsEnabled(string configDirectory)
    {
        return TryReadJsonFile(
            AgySettingsPath(configDirectory),
            root => TryProperty(root, "useG1Credits", out var prop) && prop.ValueKind == JsonValueKind.True,
            false);
    }

    private static string AgySettingsPath(string configDirectory)
    {
        return Path.Combine(configDirectory, "antigravity-cli", "settings.json");
    }

    public static RuntimeCredits? MapAgyCredits(string stdout, bool? overageEnabled = null)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(stdout.Trim());
            var data = UnwrapData(document.RootElement);
            return ExtractCreditsFromObject(data, overageEnabled);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AgyUsageSnapshot MapAgyUsage(string stdout, in DateTimeOffset observedAt)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return new(new RuntimeUsage(ObservationState.Unknown, null, [], null, true, observedAt), null);
        }

        try
        {
            using var document = JsonDocument.Parse(stdout.Trim());
            var data = UnwrapData(document.RootElement);

            var plan = ReadFirstString(data, "plan", "plan_name", "tier");
            if (plan is null && TryProperty(data, "plan", out var planObj))
            {
                plan = ReadFirstString(planObj, "name", "tier");
            }

            var windows = new List<UsageWindow>();
            if (TryProperty(data, "groups", out var groups) && groups.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in groups.EnumerateArray())
                {
                    var groupName = ReadFirstString(group, "name", "label", "title", "display_name", "id") ?? "Gemini";
                    if (TryAnyProperty(group, ["buckets", "windows",], out var groupWindows)
                        && groupWindows.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var bucket in groupWindows.EnumerateArray())
                        {
                            AddWindow(windows, bucket, groupName, inferDurationFromName: true);
                        }
                    }
                }
            }
            else if (TryProperty(data, "buckets", out var flatBuckets) && flatBuckets.ValueKind == JsonValueKind.Array)
            {
                foreach (var bucket in flatBuckets.EnumerateArray())
                {
                    AddWindow(windows, bucket, "Gemini", inferDurationFromName: true);
                }
            }

            var ordinaryAllowed = ReadOrdinaryUsageAllowed(data, windows, inferFromFullWindows: true);
            var inlineCredits = ExtractCreditsFromObject(data, null);
            if (inlineCredits is null && TryAnyProperty(data, ["credits", "model_credits", "modelCredits",], out var creditsObj))
            {
                inlineCredits = ExtractCreditsFromObject(creditsObj, null);
            }

            var state = windows.Count > 0 ? ObservationState.Current : ObservationState.Unknown;
            var timestamp = windows.Count > 0 ? observedAt : (DateTimeOffset?)null;
            return new(new RuntimeUsage(state, timestamp, windows, ordinaryAllowed, true, observedAt, inlineCredits), plan);
        }
        catch (JsonException)
        {
            return new(new RuntimeUsage(ObservationState.Unknown, null, [], null, true, observedAt), null);
        }
    }

    public static IReadOnlyList<RuntimeModel> ParseAgyModels(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return [];
        }

        var trimmed = stdout.Trim();
        var models = new List<RuntimeModel>();
        if (trimmed[0] is '[' or '{')
        {
            try
            {
                using var document = JsonDocument.Parse(trimmed);
                JsonElement array = default;
                if (document.RootElement.ValueKind == JsonValueKind.Array)
                {
                    array = document.RootElement;
                }
                else if (TryProperty(document.RootElement, "models", out var nested) && nested.ValueKind == JsonValueKind.Array)
                {
                    array = nested;
                }

                if (array.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in array.EnumerateArray())
                    {
                        var id = item.ValueKind == JsonValueKind.String
                            ? item.GetString()
                            : ReadFirstString(item, "id", "model", "name");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }

                        var displayName = item.ValueKind == JsonValueKind.Object
                            ? ReadFirstString(item, "displayName", "label", "name") ?? id
                            : id;
                        var isDefault = item.ValueKind == JsonValueKind.Object
                            && TryProperty(item, "isDefault", out var def) && def.ValueKind == JsonValueKind.True;
                        models.Add(new(id, displayName, [], null, isDefault));
                    }

                    return models;
                }
            }
            catch (JsonException)
            {
                // Fall back to line-based parsing below.
            }
        }

        var rawEntries = new List<(string Id, string DisplayName, bool IsDefault)>();
        foreach (var rawLine in trimmed.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)
                || line[0] is '#' or '-'
                || line.StartsWith("Fetching", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Available", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Model", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split('\t', 2, StringSplitOptions.TrimEntries);
            var token = parts.Length > 0
                ? parts[0].Split([' ', '\t',], StringSplitOptions.RemoveEmptyEntries)[0]
                : "";
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            var display = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1] : token;
            rawEntries.Add((token, display, rawEntries.Count == 0));
        }

        return GroupAgyEffortModels(rawEntries);
    }

    private static List<RuntimeModel> GroupAgyEffortModels(
        IReadOnlyList<(string Id, string DisplayName, bool IsDefault)> entries)
    {
        var effortOrder = new[] { "none", "low", "medium", "high", "xhigh", "max", };
        var grouped = new List<(string BaseId, string DisplayName, List<string> Efforts, bool IsDefault)>();
        var byBaseId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (id, displayName, isDefault) in entries)
        {
            var (baseId, baseDisplay, effort) = SplitAgyEffortSuffix(id, displayName, effortOrder);
            if (byBaseId.TryGetValue(baseId, out var existingIndex))
            {
                var existing = grouped[existingIndex];
                if (effort is not null && !existing.Efforts.Contains(effort, StringComparer.OrdinalIgnoreCase))
                {
                    existing.Efforts.Add(effort);
                }

                if (isDefault && !existing.IsDefault)
                {
                    grouped[existingIndex] = existing with { IsDefault = true, };
                }

                continue;
            }

            var efforts = new List<string>();
            if (effort is not null)
            {
                efforts.Add(effort);
            }

            byBaseId[baseId] = grouped.Count;
            grouped.Add((baseId, baseDisplay, efforts, isDefault));
        }

        var models = new List<RuntimeModel>(grouped.Count);
        foreach (var (baseId, displayName, efforts, isDefault) in grouped)
        {
            var orderedEfforts = efforts
                .OrderBy(e => Array.FindIndex(effortOrder, item => string.Equals(item, e, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            string? defaultEffort = null;
            if (orderedEfforts.Length > 0)
            {
                defaultEffort = orderedEfforts.FirstOrDefault(e => string.Equals(e, "high", StringComparison.OrdinalIgnoreCase))
                    ?? orderedEfforts.FirstOrDefault(e => string.Equals(e, "medium", StringComparison.OrdinalIgnoreCase))
                    ?? orderedEfforts[0];
            }

            models.Add(new(baseId, displayName, orderedEfforts, defaultEffort, isDefault));
        }

        return models;
    }

    private static (string BaseId, string BaseDisplay, string? Effort) SplitAgyEffortSuffix(
        string id,
        string displayName,
        string[] effortOrder)
    {
        foreach (var effort in effortOrder)
        {
            var suffix = $"-{effort}";
            if (!id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || id.Length <= suffix.Length)
            {
                continue;
            }

            var baseId = id[..^suffix.Length];
            var baseDisplay = displayName;
            var parenSuffix = $" ({effort})";
            if (baseDisplay.EndsWith(parenSuffix, StringComparison.OrdinalIgnoreCase) && baseDisplay.Length > parenSuffix.Length)
            {
                baseDisplay = baseDisplay[..^parenSuffix.Length].TrimEnd();
            }

            return (baseId, baseDisplay, effort);
        }

        return (id, displayName, null);
    }

    public static RuntimeUsage MapUsage(in JsonElement root, in DateTimeOffset observedAt)
    {
        var windows = new List<UsageWindow>();
        var container = root;
        if (TryProperty(root, "_meta", out var meta) && TryProperty(meta, "quota", out var quota))
        {
            container = quota;
        }
        else if (TryProperty(root, "quota", out var nestedQuota))
        {
            container = nestedQuota;
        }

        if (TryAnyProperty(container, ["windows", "buckets",], out var windowArray)
            && windowArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in windowArray.EnumerateArray())
            {
                AddWindow(windows, item, defaultBucket: null, inferDurationFromName: false);
            }
        }

        var ordinaryAllowed = ReadOrdinaryUsageAllowed(container, windows, inferFromFullWindows: false);
        var state = windows.Count > 0 ? ObservationState.Current : ObservationState.Unknown;
        return new(state, windows.Count > 0 ? observedAt : null, windows, ordinaryAllowed, true, observedAt);
    }

    public static AgentRunResult ParseHeadlessResult(
        string stdout, string stderr, int exitCode, RuntimePreference preference)
    {
        var text = stdout.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            var usageLimited = IsUsageLimitText(stderr);
            var status = usageLimited ? AgentRunStatus.UsageLimited : AgentRunStatus.Failed;
            return new(RuntimeKind.Gemini, preference.ModelId, preference.ReasoningEffort, null, null,
                status, true, null, [], string.IsNullOrWhiteSpace(stderr) ? "Gemini CLI returned no output." : stderr.Trim());
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var response = ExtractResponsePayload(root);
            var sessionId = ReadFirstString(root, "conversation_id", "session_id", "sessionId");
            var model = ReadString(root, "model") ?? preference.ModelId;
            var tokenUsage = ExtractTokenUsage(root);
            var envelopeStatus = ReadString(root, "status");
            string? errorText = null;
            if (TryProperty(root, "error", out var error))
            {
                errorText = error.ValueKind == JsonValueKind.String
                    ? error.GetString()
                    : ReadString(error, "message") ?? error.GetRawText();
            }

            if (IsUsageLimitText(errorText) || IsUsageLimitText(stderr))
            {
                return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                    AgentRunStatus.UsageLimited, true, response, [], errorText ?? "Gemini usage limit reached.", tokenUsage);
            }

            var envelopeFailed = string.Equals(envelopeStatus, "ERROR", StringComparison.OrdinalIgnoreCase)
                || string.Equals(envelopeStatus, "FAILED", StringComparison.OrdinalIgnoreCase);
            if (exitCode != 0 || envelopeFailed || !string.IsNullOrWhiteSpace(errorText))
            {
                return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                    AgentRunStatus.Failed, true, response, [], errorText ?? (string.IsNullOrWhiteSpace(stderr)
                        ? $"Gemini CLI exited with code {exitCode}." : stderr.Trim()), tokenUsage);
            }

            if (string.IsNullOrWhiteSpace(response))
            {
                var deniedTools = ExtractDeniedActions(root);
                var emptyDiagnostic = string.IsNullOrWhiteSpace(stderr)
                    ? "Gemini completed without returning any output."
                    : stderr.Trim();
                if (deniedTools.Count > 0)
                {
                    emptyDiagnostic = "Gemini stopped because tool permission was denied in headless mode: "
                        + $"{string.Join(", ", deniedTools)}.";
                }

                return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                    AgentRunStatus.Failed, true, null, [], emptyDiagnostic, tokenUsage);
            }

            return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                AgentRunStatus.Completed, false, response, [], null, tokenUsage);
        }
        catch (JsonException)
        {
            if (IsUsageLimitText(stdout) || IsUsageLimitText(stderr))
            {
                return new(RuntimeKind.Gemini, preference.ModelId, preference.ReasoningEffort, null, null,
                    AgentRunStatus.UsageLimited, true, null, [], "Gemini usage limit reached.");
            }

            return exitCode == 0
                ? new(RuntimeKind.Gemini, preference.ModelId, preference.ReasoningEffort, null, null,
                    AgentRunStatus.Completed, false, text, [], null)
                : new(RuntimeKind.Gemini, preference.ModelId, preference.ReasoningEffort, null, null,
                    AgentRunStatus.Failed, true, text, [],
                    string.IsNullOrWhiteSpace(stderr) ? $"Gemini CLI exited with code {exitCode}." : stderr.Trim());
        }
    }

    internal static AgentTokenUsage? ExtractTokenUsage(in JsonElement root)
    {
        if (!TryProperty(root, "usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var input = TryFirstLong(usage, out var inp, "input_tokens", "inputTokens") ? inp : (long?)null;
        var output = TryFirstLong(usage, out var outp, "output_tokens", "outputTokens") ? outp : (long?)null;
        var thinking = TryFirstLong(usage, out var think, "thinking_tokens", "thinkingTokens") ? think : (long?)null;
        var cached = TryFirstLong(usage, out var cache, "cache_read_tokens", "cached_input_tokens", "cachedInputTokens")
            ? cache
            : (long?)null;
        var total = TryFirstLong(usage, out var tot, "total_tokens", "totalTokens") ? tot : (long?)null;
        if (input is null && output is null && thinking is null && cached is null && total is null)
        {
            return null;
        }

        return new(input, output, thinking, cached, total);
    }

    private static bool TryFirstLong(in JsonElement element, out long value, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryProperty(element, name, out var prop)
                && prop.ValueKind == JsonValueKind.Number
                && prop.TryGetInt64(out value)
                && value >= 0)
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static string ExtractResponsePayload(in JsonElement root)
    {
        if (TryProperty(root, "structured_output", out var structuredOutput))
        {
            if (structuredOutput.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                return structuredOutput.GetRawText();
            }

            if (structuredOutput.ValueKind == JsonValueKind.String
                && structuredOutput.GetString() is { } structuredText
                && !string.IsNullOrWhiteSpace(structuredText))
            {
                return structuredText;
            }
        }

        return ReadFirstString(root, "response", "text") ?? "";
    }

    private static List<string> ExtractDeniedActions(in JsonElement root)
    {
        var actions = new List<string>();
        if (!TryProperty(root, "denied_actions", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return actions;
        }

        foreach (var item in array.EnumerateArray())
        {
            var label = item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : ReadFirstString(item, "display_name", "action");
            if (!string.IsNullOrWhiteSpace(label) && !actions.Contains(label, StringComparer.OrdinalIgnoreCase))
            {
                actions.Add(label);
            }
        }

        return actions;
    }

    internal static bool IsUsageLimitText(string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
            && (value.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase)
                || value.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase)
                || value.Contains("quota exceeded", StringComparison.OrdinalIgnoreCase)
                || value.Contains("429", StringComparison.Ordinal));
    }

    private static bool? ReadOrdinaryUsageAllowed(
        in JsonElement container, List<UsageWindow> windows, bool inferFromFullWindows)
    {
        if (TryProperty(container, "ordinaryUsageAllowed", out var allowed)
            && allowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return allowed.GetBoolean();
        }

        if (TryProperty(container, "exhausted", out var exhausted) && exhausted.ValueKind == JsonValueKind.True)
        {
            return false;
        }

        if (!inferFromFullWindows || windows.Count == 0)
        {
            return null;
        }

        // Both limits of a pool apply together. One depleted pool must not disable a healthy sibling.
        var pools = windows.GroupBy(window => RuntimeUsage.PoolForBucket(window.Bucket)).ToArray();
        if (pools.Length == 2 && pools.All(group => group.Key != RuntimeQuotaPool.Default))
        {
            return pools.Any(group => group.All(window => window.UsedPercent is >= 0 and < 99.9));
        }

        return !windows.Any(window => window.UsedPercent is >= 99.9);
    }

    private static void AddWindow(
        List<UsageWindow> windows, in JsonElement element, string? defaultBucket, bool inferDurationFromName)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var bucket = defaultBucket ?? ReadFirstString(element, "bucket", "modelId") ?? "gemini";
        var id = ReadFirstString(element, "id", "name", "label") ?? bucket;
        var label = ReadFirstString(element, "label", "name") ?? id;

        double? used = null;
        if (TryFirstNumber(element, out var remFrac, "remaining_fraction", "remainingFraction"))
        {
            used = Math.Clamp((1.0 - remFrac) * 100.0, 0, 100);
        }
        else if (TryFirstNumber(element, out var remPct, "remaining_percent", "remainingPercent"))
        {
            used = Math.Clamp(100.0 - remPct, 0, 100);
        }
        else if (TryFirstNumber(element, out var usedPct, "used_percent", "usedPercent") && usedPct >= 0)
        {
            used = Math.Clamp(usedPct, 0, 100);
        }

        int? minutes = null;
        if (TryFirstInt(element, out var mins, "window_duration_mins", "windowDurationMins") && mins > 0)
        {
            minutes = mins;
        }
        else if (TryFirstInt(element, out var secs, "window_seconds", "windowSeconds") && secs > 0)
        {
            minutes = Math.Max(1, secs / 60);
        }
        else if (inferDurationFromName)
        {
            minutes = InferDurationMinutes(id, label);
        }

        var resetsAt = TryAnyProperty(element, ["reset_time", "resetTime", "resets_at", "resetsAt",], out var resetElement)
            ? ParseTimestamp(resetElement)
            : null;
        windows.Add(new(bucket, label, used, minutes, resetsAt));
    }

    private static int? InferDurationMinutes(string id, string label)
    {
        var combined = $"{id} {label}";
        if (combined.Contains("5h", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("5-h", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("five", StringComparison.OrdinalIgnoreCase))
        {
            return 300;
        }

        if (combined.Contains("week", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("7d", StringComparison.OrdinalIgnoreCase))
        {
            return 10080;
        }

        return combined.Contains("day", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("daily", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("24h", StringComparison.OrdinalIgnoreCase)
            ? 1440
            : null;
    }

    private static DateTimeOffset? ParseTimestamp(in JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var unix)
            && unix is >= -62135596800 and <= 253402300799)
        {
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        }

        return element.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
    }

    private static T TryReadJsonFile<T>(string path, Func<JsonElement, T> read, T fallback)
    {
        if (!File.Exists(path))
        {
            return fallback;
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            return read(document.RootElement);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return fallback;
        }
    }

    private static bool IsMeteredAuthType(string? selectedType)
    {
        return !string.IsNullOrWhiteSpace(selectedType)
            && (selectedType.Contains("api-key", StringComparison.OrdinalIgnoreCase)
                || selectedType.Contains("vertex", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadFirstString(in JsonElement value, params string[] names)
    {
        foreach (var name in names)
        {
            if (ReadString(value, name) is { } text)
            {
                return text;
            }
        }

        return null;
    }

    private static JsonElement UnwrapData(in JsonElement root)
    {
        if (TryProperty(root, "command", out var command) && TryProperty(command, "data", out var commandData))
        {
            return commandData;
        }

        return TryProperty(root, "data", out var nestedData) ? nestedData : root;
    }

    private static RuntimeCredits? ExtractCreditsFromObject(in JsonElement obj, bool? defaultOverageEnabled)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        decimal? balance = TryFirstDecimal(obj, out var parsedBalance, "remaining_credits", "remainingCredits", "balance")
            ? parsedBalance
            : null;
        var unlimitedFlag = TryFirstBool(obj, ["unlimited", "isUnlimited",]);
        var hasCreditsFlag = TryFirstBool(obj, ["hasCredits", "has_credits",]);
        if (balance is null && unlimitedFlag is null && hasCreditsFlag is null)
        {
            return null;
        }

        var isUnlimited = unlimitedFlag is true;
        var effectiveHasCredits = isUnlimited || (balance is { } b ? b > 0m : hasCreditsFlag is true);
        var effectiveOverage = TryFirstBool(obj, ["overage_enabled", "overageEnabled",]) ?? defaultOverageEnabled;
        return new(effectiveHasCredits, isUnlimited, balance, effectiveOverage);
    }

    private static bool? TryFirstBool(in JsonElement element, in ReadOnlySpan<string> names)
    {
        return TryAnyProperty(element, names, out var prop)
            && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean()
            : null;
    }

    private static bool TryFirstDecimal(in JsonElement element, out decimal value, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryProperty(element, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out value))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String
                && decimal.TryParse(prop.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0m;
        return false;
    }

    private static bool TryFirstNumber(in JsonElement element, out double value, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryProperty(element, name, out var prop)
                && prop.ValueKind == JsonValueKind.Number
                && prop.TryGetDouble(out value)
                && double.IsFinite(value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static bool TryFirstInt(in JsonElement element, out int value, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryProperty(element, name, out var prop)
                && prop.ValueKind == JsonValueKind.Number
                && prop.TryGetInt32(out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static bool TryAnyProperty(in JsonElement value, in ReadOnlySpan<string> names, out JsonElement property)
    {
        foreach (var name in names)
        {
            if (TryProperty(value, name, out property))
            {
                return true;
            }
        }

        property = default;
        return false;
    }

    private static string? ReadString(in JsonElement value, string name)
    {
        return TryProperty(value, name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    private static bool TryProperty(in JsonElement value, string name, out JsonElement property)
    {
        property = default;
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out property);
    }
}