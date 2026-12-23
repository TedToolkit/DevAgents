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
            var sessionId = ReadString(root, "session_id") ?? ReadString(root, "sessionId");
            var model = ReadString(root, "model") ?? preference.ModelId;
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

            if (exitCode != 0 || !string.IsNullOrWhiteSpace(errorText))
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
        if (TryProperty(element, "resetsAt", out var resetElement))
        {
            resetsAt = ParseTimestamp(resetElement);
        }
        else if (TryProperty(element, "resetTime", out var resetTimeElement))
        {
            resetsAt = ParseTimestamp(resetTimeElement);
        }

        windows.Add(new UsageWindow(bucket, name, used, minutes, resetsAt));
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