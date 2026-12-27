// -----------------------------------------------------------------------
// <copyright file="AcpPermissionEvaluator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;

namespace DevAgents.Infrastructure.Agents;

internal static class AcpPermissionEvaluator
{
    public static (AcpProtocolModels.PermissionResponse Response, bool Allowed, string ToolName, string Target) Evaluate(
        bool writable,
        AgentEffect allowedEffects,
        string workingDirectory,
        in JsonElement permissionParams)
    {
        var toolCall = permissionParams.TryGetProperty("toolCall", out var callElement)
            ? callElement
            : default;
        var kind = ReadString(toolCall, "kind") ?? "unknown";
        var title = ReadString(toolCall, "title") ?? kind;
        var target = ExtractFirstPath(toolCall) ?? title;

        var isAllowed = IsPermitted(writable, allowedEffects, workingDirectory, kind, toolCall);
        var optionId = SelectOptionId(permissionParams, isAllowed);
        if (optionId is not null)
        {
            return (
                new AcpProtocolModels.PermissionResponse(new AcpProtocolModels.PermissionOutcome("selected", optionId)),
                isAllowed,
                title,
                target);
        }

        return (
            new AcpProtocolModels.PermissionResponse(new AcpProtocolModels.PermissionOutcome("cancelled")),
            false,
            title,
            target);
    }

    private static bool IsPermitted(
        bool writable,
        AgentEffect allowedEffects,
        string workingDirectory,
        string kind,
        in JsonElement toolCall)
    {
        if (IsReadOnlyKind(kind))
        {
            return IsWithinWorkingDirectoryIfPresent(workingDirectory, toolCall);
        }

        if (!writable)
        {
            return false;
        }

        if (IsFileMutationKind(kind))
        {
            var canWriteFiles = (allowedEffects & (AgentEffect.WriteWorktreeCode | AgentEffect.WriteWorktreeTests)) != 0;
            return canWriteFiles && IsWithinWorkingDirectoryIfPresent(workingDirectory, toolCall);
        }

        return IsCommandKind(kind)
            && (allowedEffects & (AgentEffect.RunVerificationScript | AgentEffect.WriteWorktreeCode)) != 0;
    }

    private static bool IsReadOnlyKind(string kind)
    {
        return kind.ToUpperInvariant() switch
        {
            "READ" or "SEARCH" or "FETCH" or "THINK" or "INSPECT" => true,
            _ => false,
        };
    }

    private static bool IsFileMutationKind(string kind)
    {
        return kind.ToUpperInvariant() switch
        {
            "EDIT" or "WRITE" or "DELETE" or "MOVE" => true,
            _ => false,
        };
    }

    private static bool IsCommandKind(string kind)
    {
        return kind.ToUpperInvariant() switch
        {
            "EXECUTE" or "BASH" or "TERMINAL" or "COMMAND" => true,
            _ => false,
        };
    }

    private static bool IsWithinWorkingDirectoryIfPresent(string workingDirectory, in JsonElement toolCall)
    {
        var canonicalRoot = Path.GetFullPath(workingDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (toolCall.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        if (toolCall.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Array)
        {
            foreach (var location in locations.EnumerateArray())
            {
                var path = ReadString(location, "path");
                if (!string.IsNullOrWhiteSpace(path) && !IsPathInsideRoot(path, canonicalRoot, comparison))
                {
                    return false;
                }
            }
        }

        if (toolCall.TryGetProperty("rawInput", out var rawInput) && rawInput.ValueKind == JsonValueKind.Object)
        {
            var path = ReadString(rawInput, "path") ?? ReadString(rawInput, "file_path") ?? ReadString(rawInput, "filePath");
            if (!string.IsNullOrWhiteSpace(path) && !IsPathInsideRoot(path, canonicalRoot, comparison))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPathInsideRoot(string candidatePath, string canonicalRoot, StringComparison comparison)
    {
        try
        {
            var combined = Path.IsPathRooted(candidatePath)
                ? candidatePath
                : Path.Combine(canonicalRoot, candidatePath);
            var full = Path.GetFullPath(combined)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(full, canonicalRoot, comparison)
                || full.StartsWith(canonicalRoot + Path.DirectorySeparatorChar, comparison);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string? ExtractFirstPath(in JsonElement toolCall)
    {
        if (toolCall.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (toolCall.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Array)
        {
            foreach (var location in locations.EnumerateArray())
            {
                var path = ReadString(location, "path");
                if (!string.IsNullOrWhiteSpace(path))
                {
                    return path;
                }
            }
        }

        return toolCall.TryGetProperty("rawInput", out var rawInput) && rawInput.ValueKind == JsonValueKind.Object
            ? ReadString(rawInput, "path") ?? ReadString(rawInput, "file_path") ?? ReadString(rawInput, "filePath")
            : null;
    }

    private static string? SelectOptionId(in JsonElement permissionParams, bool allow)
    {
        if (!permissionParams.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var preferredOnce = allow ? "allow_once" : "reject_once";
        var preferredAlways = allow ? "allow_always" : "reject_always";
        string? fallback = null;

        foreach (var option in options.EnumerateArray())
        {
            var kind = ReadString(option, "kind");
            var optionId = ReadString(option, "optionId");
            if (string.IsNullOrWhiteSpace(optionId))
            {
                continue;
            }

            if (string.Equals(kind, preferredOnce, StringComparison.OrdinalIgnoreCase))
            {
                return optionId;
            }

            if (string.Equals(kind, preferredAlways, StringComparison.OrdinalIgnoreCase))
            {
                fallback ??= optionId;
            }
        }

        return fallback;
    }

    private static string? ReadString(in JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }
}