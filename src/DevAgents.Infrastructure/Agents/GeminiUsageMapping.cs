// -----------------------------------------------------------------------
// <copyright file="GeminiUsageMapping.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
        var selectedType = ReadSelectedAuthType(Path.Combine(configDirectory, "settings.json"));
        var isMetered = IsMeteredAuthType(selectedType)
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY"))
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GOOGLE_API_KEY"));

        var accountEmail = ReadActiveAccountEmail(Path.Combine(configDirectory, "google_accounts.json"));
        var hasOAuthCreds = HasNonEmptyJsonFile(Path.Combine(configDirectory, "oauth_creds.json"));
        var isOAuthSelected = string.IsNullOrWhiteSpace(selectedType)
            || selectedType.Contains("oauth", StringComparison.OrdinalIgnoreCase);

        var hasOAuth = !isMetered && isOAuthSelected && (hasOAuthCreds || !string.IsNullOrWhiteSpace(accountEmail));
        return new(isMetered, hasOAuth, accountEmail, selectedType);
    }

    public static bool IsAgyMeteredProviderConfigured(string configDirectory)
    {
        var settingsPath = Path.Combine(configDirectory, "antigravity-cli", "settings.json");
        if (!File.Exists(settingsPath))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(settingsPath);
            using var document = JsonDocument.Parse(stream);
            var provider = ReadString(document.RootElement, "modelProvider");
            return string.Equals(provider, "gemini", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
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
            var root = document.RootElement;
            var data = root;
            if (TryProperty(root, "command", out var command) && TryProperty(command, "data", out var commandData))
            {
                data = commandData;
            }
            else if (TryProperty(root, "data", out var nestedData))
            {
                data = nestedData;
            }

            var plan = ReadString(data, "plan") ?? ReadString(data, "plan_name") ?? ReadString(data, "tier");
            if (plan is null && TryProperty(data, "plan", out var planObj))
            {
                plan = ReadString(planObj, "name") ?? ReadString(planObj, "tier");
            }

            var windows = new List<UsageWindow>();
            if (TryProperty(data, "groups", out var groups) && groups.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in groups.EnumerateArray())
                {
                    var groupName = ReadString(group, "name")
                        ?? ReadString(group, "label")
                        ?? ReadString(group, "title")
                        ?? ReadString(group, "display_name")
                        ?? ReadString(group, "id")
                        ?? "Gemini";
                    if (TryProperty(group, "buckets", out var groupBuckets) && groupBuckets.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var bucket in groupBuckets.EnumerateArray())
                        {
                            AddAgyBucketWindow(windows, groupName, bucket);
                        }
                    }
                    else if (TryProperty(group, "windows", out var groupWindows) && groupWindows.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var bucket in groupWindows.EnumerateArray())
                        {
                            AddAgyBucketWindow(windows, groupName, bucket);
                        }
                    }
                }
            }
            else if (TryProperty(data, "buckets", out var flatBuckets) && flatBuckets.ValueKind == JsonValueKind.Array)
            {
                foreach (var bucket in flatBuckets.EnumerateArray())
                {
                    AddAgyBucketWindow(windows, "Gemini", bucket);
                }
            }

            bool? ordinaryAllowed = null;
            if (TryProperty(data, "ordinaryUsageAllowed", out var allowed)
                && allowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                ordinaryAllowed = allowed.GetBoolean();
            }
            else if (TryProperty(data, "exhausted", out var exhausted) && exhausted.ValueKind == JsonValueKind.True)
            {
                ordinaryAllowed = false;
            }
            else if (windows.Count > 0)
            {
                ordinaryAllowed = !windows.Any(window => window.UsedPercent is >= 99.9);
            }

            var state = windows.Count > 0 ? ObservationState.Current : ObservationState.Unknown;
            return new(new RuntimeUsage(state, windows.Count > 0 ? observedAt : null, windows, ordinaryAllowed, true, observedAt), plan);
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
        if (trimmed.Length > 0 && trimmed[0] is '[' or '{')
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
                            : ReadString(item, "id") ?? ReadString(item, "model") ?? ReadString(item, "name");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }

                        var displayName = item.ValueKind == JsonValueKind.Object
                            ? ReadString(item, "displayName") ?? ReadString(item, "label") ?? ReadString(item, "name") ?? id
                            : id;
                        var isDefault = item.ValueKind == JsonValueKind.Object
                            && TryProperty(item, "isDefault", out var def) && def.ValueKind == JsonValueKind.True;
                        models.Add(new RuntimeModel(id, displayName, [], null, isDefault));
                    }

                    return models;
                }
            }
            catch (JsonException)
            {
                // Fall back to line-based parsing below.
            }
        }

        foreach (var rawLine in trimmed.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)
                || line[0] is '#' or '-'
                || line.StartsWith("Available", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Model", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var token = line.Split([' ', '\t',], StringSplitOptions.RemoveEmptyEntries)[0];
            if (string.IsNullOrWhiteSpace(token) || models.Any(item => string.Equals(item.Id, token, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            models.Add(new RuntimeModel(token, token, [], null, models.Count == 0));
        }

        return models;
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

        if (TryProperty(container, "windows", out var windowArray) && windowArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in windowArray.EnumerateArray())
            {
                AddWindow(windows, item);
            }
        }
        else if (TryProperty(container, "buckets", out var bucketArray) && bucketArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in bucketArray.EnumerateArray())
            {
                AddWindow(windows, item);
            }
        }

        bool? ordinaryAllowed = null;
        if (TryProperty(container, "ordinaryUsageAllowed", out var allowed)
            && allowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            ordinaryAllowed = allowed.GetBoolean();
        }
        else if (TryProperty(container, "exhausted", out var exhausted) && exhausted.ValueKind == JsonValueKind.True)
        {
            ordinaryAllowed = false;
        }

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
            var response = ReadString(root, "response") ?? ReadString(root, "text") ?? "";
            var sessionId = ReadString(root, "conversation_id")
                ?? ReadString(root, "session_id")
                ?? ReadString(root, "sessionId");
            var model = ReadString(root, "model") ?? preference.ModelId;
            var envelopeStatus = ReadString(root, "status");
            string? errorText = null;
            if (TryProperty(root, "error", out var error))
            {
                errorText = error.ValueKind == JsonValueKind.String
                    ? error.GetString()
                    : ReadString(error, "message") ?? error.GetRawText();
            }

            var usageLimited = IsUsageLimitText(errorText) || IsUsageLimitText(stderr);
            if (usageLimited)
            {
                return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                    AgentRunStatus.UsageLimited, true, response, [], errorText ?? "Gemini usage limit reached.");
            }

            var envelopeFailed = string.Equals(envelopeStatus, "ERROR", StringComparison.OrdinalIgnoreCase)
                || string.Equals(envelopeStatus, "FAILED", StringComparison.OrdinalIgnoreCase);
            if (exitCode != 0 || envelopeFailed || !string.IsNullOrWhiteSpace(errorText))
            {
                return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                    AgentRunStatus.Failed, true, response, [], errorText ?? (string.IsNullOrWhiteSpace(stderr)
                        ? $"Gemini CLI exited with code {exitCode}." : stderr.Trim()));
            }

            return new(RuntimeKind.Gemini, model, preference.ReasoningEffort, sessionId, null,
                AgentRunStatus.Completed, false, response, [], null);
        }
        catch (JsonException)
        {
            var usageLimited = IsUsageLimitText(stdout) || IsUsageLimitText(stderr);
            if (usageLimited)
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

    internal static bool IsUsageLimitText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase)
            || value.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase)
            || value.Contains("quota exceeded", StringComparison.OrdinalIgnoreCase)
            || value.Contains("429", StringComparison.Ordinal);
    }

    private static void AddAgyBucketWindow(List<UsageWindow> windows, string groupName, in JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var id = ReadString(element, "id") ?? ReadString(element, "name") ?? ReadString(element, "label") ?? groupName;
        var label = ReadString(element, "label") ?? ReadString(element, "name") ?? id;
        double? used = null;
        if (TryNumber(element, "remaining_fraction", out var remFrac)
            || TryNumber(element, "remainingFraction", out remFrac))
        {
            used = Math.Clamp((1.0 - remFrac) * 100.0, 0, 100);
        }
        else if (TryNumber(element, "remaining_percent", out var remPct)
            || TryNumber(element, "remainingPercent", out remPct))
        {
            used = Math.Clamp(100.0 - remPct, 0, 100);
        }
        else if (TryNumber(element, "used_percent", out var usedPct)
            || TryNumber(element, "usedPercent", out usedPct))
        {
            used = Math.Clamp(usedPct, 0, 100);
        }

        int? minutes = null;
        if (TryInt(element, "window_duration_mins", out var mins) || TryInt(element, "windowDurationMins", out mins))
        {
            minutes = mins > 0 ? mins : null;
        }
        else if (TryInt(element, "window_seconds", out var secs) || TryInt(element, "windowSeconds", out secs))
        {
            minutes = secs > 0 ? Math.Max(1, secs / 60) : null;
        }
        else
        {
            minutes = InferDurationMinutes(id, label);
        }

        DateTimeOffset? resetsAt = null;
        if (TryProperty(element, "reset_time", out var resetElement)
            || TryProperty(element, "resetTime", out resetElement)
            || TryProperty(element, "resets_at", out resetElement)
            || TryProperty(element, "resetsAt", out resetElement))
        {
            resetsAt = ParseTimestamp(resetElement);
        }

        windows.Add(new UsageWindow(groupName, label, used, minutes, resetsAt));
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

    private static void AddWindow(List<UsageWindow> windows, in JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var bucket = ReadString(element, "bucket") ?? ReadString(element, "modelId") ?? "gemini";
        var name = ReadString(element, "name") ?? ReadString(element, "label") ?? bucket;
        double? used = null;
        if (TryProperty(element, "usedPercent", out var percent) && percent.ValueKind == JsonValueKind.Number
            && percent.TryGetDouble(out var value) && double.IsFinite(value) && value >= 0)
        {
            used = Math.Clamp(value, 0, 100);
        }
        else if (TryProperty(element, "remainingFraction", out var remaining) && remaining.ValueKind == JsonValueKind.Number
            && remaining.TryGetDouble(out var fraction) && double.IsFinite(fraction))
        {
            used = Math.Clamp((1.0 - fraction) * 100.0, 0, 100);
        }

        int? minutes = null;
        if (TryProperty(element, "windowDurationMins", out var mins) && mins.ValueKind == JsonValueKind.Number
            && mins.TryGetInt32(out var minVal) && minVal > 0)
        {
            minutes = minVal;
        }
        else if (TryProperty(element, "windowSeconds", out var secs) && secs.ValueKind == JsonValueKind.Number
            && secs.TryGetInt32(out var secVal) && secVal > 0)
        {
            minutes = Math.Max(1, secVal / 60);
        }

        DateTimeOffset? resetsAt = null;
        if (TryProperty(element, "resetsAt", out var resetElement)
            || TryProperty(element, "resetTime", out resetElement))
        {
            resetsAt = ParseTimestamp(resetElement);
        }

        windows.Add(new UsageWindow(bucket, name, used, minutes, resetsAt));
    }

    private static bool TryNumber(in JsonElement element, string name, out double value)
    {
        value = 0;
        return TryProperty(element, name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static bool TryInt(in JsonElement element, string name, out int value)
    {
        value = 0;
        return TryProperty(element, name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt32(out value);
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

    private static string? ReadSelectedAuthType(string settingsPath)
    {
        if (!File.Exists(settingsPath))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(settingsPath);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (ReadString(root, "selectedAuthType") is { } top)
            {
                return top;
            }

            if (TryProperty(root, "security", out var security) && TryProperty(security, "auth", out var auth))
            {
                return ReadString(auth, "selectedType");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // Treat unreadable settings as absent so inspection does not crash.
        }

        return null;
    }

    private static string? ReadActiveAccountEmail(string accountsPath)
    {
        if (!File.Exists(accountsPath))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(accountsPath);
            using var document = JsonDocument.Parse(stream);
            return ReadString(document.RootElement, "active");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool HasNonEmptyJsonFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.EnumerateObject().Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private static bool IsMeteredAuthType(string? selectedType)
    {
        return !string.IsNullOrWhiteSpace(selectedType)
            && (selectedType.Contains("api-key", StringComparison.OrdinalIgnoreCase)
                || selectedType.Contains("vertex", StringComparison.OrdinalIgnoreCase));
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