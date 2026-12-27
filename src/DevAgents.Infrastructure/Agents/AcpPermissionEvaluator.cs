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
    private enum ToolKindCategory
    {
        Unknown = 0,

        ReadOnly = 1,

        FileMutation = 2,

        Command = 3,
    }

    public static (AcpProtocolModels.PermissionResponse Response, bool Allowed, string ToolName, string Target) Evaluate(
        bool writable,
        AgentEffect allowedEffects,
        string workingDirectory,
        in JsonElement permissionParams)
    {
        var toolCall = permissionParams.TryGetProperty("toolCall", out var callElement)
            ? callElement
            : default;
        var kind = AcpProtocolModels.ReadString(toolCall, "kind") ?? "unknown";
        var title = AcpProtocolModels.ReadString(toolCall, "title") ?? kind;
        var paths = ExtractToolPaths(toolCall);
        var target = paths.Count > 0 ? paths[0] : title;

        var isAllowed = IsPermitted(writable, allowedEffects, workingDirectory, kind, paths);
        var optionId = SelectOptionId(permissionParams, isAllowed);
        var outcome = optionId is not null
            ? new AcpProtocolModels.PermissionOutcome("selected", optionId)
            : new AcpProtocolModels.PermissionOutcome("cancelled");
        return (new AcpProtocolModels.PermissionResponse(outcome), isAllowed && optionId is not null, title, target);
    }

    private static bool IsPermitted(
        bool writable,
        AgentEffect allowedEffects,
        string workingDirectory,
        string kind,
        IReadOnlyList<string> paths)
    {
        return ClassifyKind(kind) switch
        {
            ToolKindCategory.ReadOnly => ArePathsInsideRoot(workingDirectory, paths),
            ToolKindCategory.FileMutation => writable
                && (allowedEffects & (AgentEffect.WriteWorktreeCode | AgentEffect.WriteWorktreeTests)) != 0
                && ArePathsInsideRoot(workingDirectory, paths),
            ToolKindCategory.Command => writable
                && (allowedEffects & (AgentEffect.RunVerificationScript | AgentEffect.WriteWorktreeCode)) != 0,
            _ => false,
        };
    }

    private static ToolKindCategory ClassifyKind(string kind)
    {
        return kind.ToUpperInvariant() switch
        {
            "READ" or "SEARCH" or "FETCH" or "THINK" or "INSPECT" => ToolKindCategory.ReadOnly,
            "EDIT" or "WRITE" or "DELETE" or "MOVE" => ToolKindCategory.FileMutation,
            "EXECUTE" or "BASH" or "TERMINAL" or "COMMAND" => ToolKindCategory.Command,
            _ => ToolKindCategory.Unknown,
        };
    }

    private static List<string> ExtractToolPaths(in JsonElement toolCall)
    {
        var paths = new List<string>();
        if (toolCall.ValueKind != JsonValueKind.Object)
        {
            return paths;
        }

        if (toolCall.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Array)
        {
            foreach (var location in locations.EnumerateArray())
            {
                var path = AcpProtocolModels.ReadString(location, "path");
                if (!string.IsNullOrWhiteSpace(path))
                {
                    paths.Add(path);
                }
            }
        }

        if (toolCall.TryGetProperty("rawInput", out var rawInput) && rawInput.ValueKind == JsonValueKind.Object)
        {
            var rawPath = AcpProtocolModels.ReadString(rawInput, "path")
                ?? AcpProtocolModels.ReadString(rawInput, "file_path")
                ?? AcpProtocolModels.ReadString(rawInput, "filePath");
            if (!string.IsNullOrWhiteSpace(rawPath))
            {
                paths.Add(rawPath);
            }
        }

        return paths;
    }

    private static bool ArePathsInsideRoot(string workingDirectory, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return true;
        }

        var canonicalRoot = Path.GetFullPath(workingDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        foreach (var candidatePath in paths)
        {
            try
            {
                var combined = Path.IsPathRooted(candidatePath)
                    ? candidatePath
                    : Path.Combine(canonicalRoot, candidatePath);
                var full = Path.GetFullPath(combined)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.Equals(full, canonicalRoot, comparison)
                    && !full.StartsWith(canonicalRoot + Path.DirectorySeparatorChar, comparison))
                {
                    return false;
                }
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        return true;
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
            var kind = AcpProtocolModels.ReadString(option, "kind");
            var optionId = AcpProtocolModels.ReadString(option, "optionId");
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
}