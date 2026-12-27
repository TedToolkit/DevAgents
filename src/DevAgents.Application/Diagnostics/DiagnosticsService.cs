// -----------------------------------------------------------------------
// <copyright file="DiagnosticsService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Diagnostics;

[Singleton<IDiagnosticsService>]
public sealed partial class DiagnosticsService(
    IDiagnosticSnapshotStore snapshotStore,
    IDiagnosticLogReader logReader,
    IAiRunDiagnosticStore runStore,
    TimeProvider time,
    IAgentActivityService? activity = null,
    ILogger<DiagnosticsService>? logger = null) : IDiagnosticsService
{
    private const int MAX_LOG_LINES = 400;

    private const int SUMMARY_LOG_TAIL_LINES = 120;

    private const int MAX_RECENT_ACTIVITIES = 15;

    public string LogsDirectory
    {
        get
        {
            return logReader.LogsDirectory;
        }
    }

    public string DiagnosticsDirectory
    {
        get
        {
            return snapshotStore.DiagnosticsDirectory;
        }
    }

    public Task<DiagnosticSnapshotResult> CaptureSnapshotAsync(
        DiagnosticSnapshotRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.UiContext);
        cancellationToken.ThrowIfCancellationRequested();

        var capturedAt = time.GetUtcNow();
        var snapshotId = $"snap-{capturedAt:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var windowMinutes = Math.Max(1, request.RecentLogWindowMinutes);
        var since = capturedAt.AddMinutes(-windowMinutes);
        var logLines = logReader.ReadRecentLines(since, MAX_LOG_LINES)
            .Select(line => DiagnosticTextSanitizer.Sanitize(line, 4096))
            .ToArray();

        var maxRuns = Math.Clamp(request.MaxRecentRuns, 0, 20);
        var recentRuns = maxRuns > 0
            ? runStore.ReadRecent(request.UiContext.ProjectStateId, request.UiContext.ObjectId, maxRuns)
            : [];

        var linkedStateFiles = CollectLinkedStateFiles(request.UiContext);
        var recentActivities = CollectRecentActivities(request.UiContext);
        var sanitizedNote = string.IsNullOrWhiteSpace(request.UserNote)
            ? null
            : DiagnosticTextSanitizer.Sanitize(request.UserNote.Trim(), 8192);

        var bundleDirectory = Path.Combine(snapshotStore.DiagnosticsDirectory, "snapshots", snapshotId);
        var summaryPath = Path.Combine(bundleDirectory, "summary.md");
        var snapshotJsonPath = Path.Combine(bundleDirectory, "snapshot.json");
        var recentLogPath = Path.Combine(bundleDirectory, "recent.log");

        var summaryMarkdown = BuildSummaryMarkdown(
            snapshotId,
            capturedAt,
            request.Category,
            sanitizedNote,
            request.UiContext,
            logLines,
            recentRuns,
            linkedStateFiles,
            recentActivities);

        var promptSnippet = BuildPromptSnippet(
            snapshotId,
            request.Category,
            sanitizedNote,
            request.UiContext,
            summaryPath,
            snapshotJsonPath,
            recentLogPath,
            bundleDirectory,
            recentRuns,
            linkedStateFiles);

        var result = snapshotStore.WriteSnapshot(new DiagnosticSnapshotWriteRequest(
            snapshotId,
            capturedAt,
            request.Category,
            sanitizedNote,
            request.UiContext,
            logLines,
            recentRuns,
            linkedStateFiles,
            recentActivities,
            summaryMarkdown,
            promptSnippet));

        if (logger?.IsEnabled(LogLevel.Information) == true)
        {
            var categoryName = request.Category.ToString();
            LogSnapshotCaptured(
                logger,
                result.SnapshotId,
                categoryName,
                result.IncludedAiRunCount,
                result.IncludedLogLines,
                result.LinkedStateFiles.Count);
        }

        return Task.FromResult(result);
    }

    private static List<string> CollectLinkedStateFiles(DiagnosticUiContext uiContext)
    {
        if (string.IsNullOrWhiteSpace(uiContext.ProjectRepositoryPath)
            || !Directory.Exists(uiContext.ProjectRepositoryPath))
        {
            return [];
        }

        var devAgentsRoot = Path.Combine(uiContext.ProjectRepositoryPath, ".devagents");
        if (!Directory.Exists(devAgentsRoot))
        {
            return [];
        }

        var files = new List<string>();
        if (uiContext.ObjectId is { } objectId && objectId > 0)
        {
            if (string.Equals(uiContext.ObjectKind, "Task", StringComparison.OrdinalIgnoreCase))
            {
                AddIfExists(files, Path.Combine(devAgentsRoot, "tasks", "items", $"task-{objectId}.json"));
                AddIfExists(files, Path.Combine(devAgentsRoot, "tasks", "archive", $"task-{objectId}.json"));
            }
            else if (string.Equals(uiContext.ObjectKind, "Issue", StringComparison.OrdinalIgnoreCase))
            {
                AddIfExists(files, Path.Combine(devAgentsRoot, "issues", "items", $"issue-{objectId}.json"));
            }
        }

        AddIfExists(files, Path.Combine(devAgentsRoot, "conversations", "state.json"));
        return files;
    }

    private static void AddIfExists(List<string> files, string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        files.Add(Path.GetFullPath(path));
    }

    private string[] CollectRecentActivities(DiagnosticUiContext uiContext)
    {
        if (activity is null)
        {
            return Array.Empty<string>();
        }

        var messages = activity.State.Messages;
        if (messages.Count == 0)
        {
            return Array.Empty<string>();
        }

        IEnumerable<AgentActivityMessage> ordered = uiContext.ProjectStateId is { } projectId
            ? messages
                .OrderByDescending(item => item.Target.ProjectStateId == projectId)
                .ThenByDescending(item => uiContext.ObjectId is { } objId && item.Target.ObjectId == objId)
                .ThenByDescending(item => item.Timestamp)
            : messages.OrderByDescending(item => item.Timestamp);

        return ordered
            .Take(MAX_RECENT_ACTIVITIES)
            .Select(item =>
            {
                var target = string.IsNullOrWhiteSpace(item.Target.ProjectName)
                    ? "Workspace"
                    : item.Target.ProjectName;
                var objRef = item.Target.ObjectId is { } id ? $" #{id}" : "";
                var title = string.IsNullOrWhiteSpace(item.SubjectTitle) ? "" : $" — {item.SubjectTitle}";
                var detail = string.IsNullOrWhiteSpace(item.Detail) ? "" : $" ({item.Detail})";
                return $"{item.Timestamp:yyyy-MM-dd HH:mm:ss}Z [{item.Attention}] "
                    + $"{target}{objRef} · {item.AgentRole} · {item.EventKind}{title}{detail}";
            })
            .ToArray();
    }

    private string BuildSummaryMarkdown(
        string snapshotId,
        in DateTimeOffset capturedAt,
        DiagnosticFeedbackCategory category,
        string? userNote,
        DiagnosticUiContext uiContext,
        string[] logLines,
        IReadOnlyList<StoredAiRunDiagnostic> recentRuns,
        List<string> linkedStateFiles,
        string[] recentActivities)
    {
        var sb = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"# DevAgents Diagnostic Snapshot: {snapshotId}")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"- **Captured (UTC)**: `{capturedAt:yyyy-MM-dd HH:mm:ss}Z`")
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"- **Captured (Local)**: `{capturedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- **App Version**: `{snapshotStore.ApplicationVersion}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- **OS**: `{RuntimeInformation.OSDescription}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- **Category**: `{category}`")
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"- **User Note**: {(string.IsNullOrWhiteSpace(userNote) ? "_None provided_" : userNote)}")
            .AppendLine()
            .AppendLine("## Target Context")
            .AppendLine();

        AppendContextRow(sb, "Breadcrumb", uiContext.BreadcrumbPath);
        AppendContextRow(sb, "Workspace", FormatWorkspace(uiContext));
        AppendContextRow(sb, "Project", uiContext.ProjectName);
        AppendContextRow(sb, "Project Repo Path", uiContext.ProjectRepositoryPath);
        AppendContextRow(sb, "Project State Id", uiContext.ProjectStateId?.ToString());
        AppendContextRow(sb, "Active Surface", FormatSurface(uiContext));
        AppendContextRow(sb, "Target Object", FormatTargetObject(uiContext));
        AppendContextRow(sb, "Chat Pane", uiContext.IsChatOpen ? $"Open ({uiContext.ChatScopeTitle ?? "Default"})" : "Closed");
        AppendContextRow(sb, "Live Status", uiContext.ActiveStatusText);
        AppendContextRow(sb, "Runtime Summary", uiContext.RuntimeSummary);

        sb.AppendLine()
            .AppendLine("## Linked Repository State Files")
            .AppendLine();

        if (linkedStateFiles.Count == 0)
        {
            sb.AppendLine("_No linked `.devagents/` state files found for the current selection._");
        }
        else
        {
            foreach (var file in linkedStateFiles)
            {
                var name = Path.GetFileName(file);
                sb.AppendLine(CultureInfo.InvariantCulture, $"- `{file}` (bundle copy: `context/{name}`)");
            }
        }

        sb.AppendLine()
            .AppendLine("## Recent AI Runs")
            .AppendLine();

        if (recentRuns.Count == 0)
        {
            sb.AppendLine("_No recorded AI runs matched the current window._");
        }
        else
        {
            sb.AppendLine("| DiagnosticRunId | Started (UTC) | Role / Stage | Runtime / Model | Status | Duration | Tokens | File |")
                .AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");

            foreach (var stored in recentRuns)
            {
                var run = stored.Record;
                var roleStage = string.Join(
                    " / ",
                    new[] { run.Context?.Role, run.Context?.Stage, run.Context?.Source, }
                        .Where(static s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.Ordinal));
                if (string.IsNullOrWhiteSpace(roleStage))
                {
                    roleStage = run.Priority;
                }

                var runtimeModel = string.Join(
                    " · ",
                    new[] { run.Runtime?.ToString(), run.ModelId, }
                        .Where(static s => !string.IsNullOrWhiteSpace(s)));
                var tokens = run.TokenUsage?.EffectiveTotal is { } total
                    ? total.ToString(CultureInfo.InvariantCulture)
                    : "-";
                var fileName = Path.GetFileName(stored.FilePath);
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"| `{run.DiagnosticRunId}` | `{run.StartedAt:HH:mm:ss}Z` | {EscapeTableCell(roleStage)} | "
                    + $"{EscapeTableCell(runtimeModel)} | `{run.Status}` | {run.DurationMs} ms | {tokens} | `runs/{fileName}` |");
            }
        }

        sb.AppendLine()
            .AppendLine("## Recent Agent Activity")
            .AppendLine();

        if (recentActivities.Length == 0)
        {
            sb.AppendLine("_No recent agent activity entries._");
        }
        else
        {
            foreach (var entry in recentActivities)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {entry}");
            }
        }

        var tailCount = Math.Min(logLines.Length, SUMMARY_LOG_TAIL_LINES);
        sb.AppendLine()
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"## Recent Log Tail (last {tailCount} of {logLines.Length} lines; full excerpt in `recent.log`)")
            .AppendLine();

        if (logLines.Length == 0)
        {
            sb.AppendLine("_No log lines found within the selected time window._");
        }
        else
        {
            sb.AppendLine("```text");
            var start = Math.Max(0, logLines.Length - SUMMARY_LOG_TAIL_LINES);
            for (var i = start; i < logLines.Length; i++)
            {
                sb.AppendLine(logLines[i]);
            }

            sb.AppendLine("```");
        }

        return sb.ToString();
    }

    private string BuildPromptSnippet(
        string snapshotId,
        DiagnosticFeedbackCategory category,
        string? userNote,
        DiagnosticUiContext uiContext,
        string summaryPath,
        string snapshotJsonPath,
        string recentLogPath,
        string bundleDirectory,
        IReadOnlyList<StoredAiRunDiagnostic> recentRuns,
        List<string> linkedStateFiles)
    {
        var sb = new StringBuilder()
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"[DevAgents Feedback Snapshot `{snapshotId}` | Category: `{category}` | App: `{snapshotStore.ApplicationVersion}`]");

        var targetSummary = FormatTargetSummary(uiContext);
        if (!string.IsNullOrWhiteSpace(targetSummary))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Target: {targetSummary}");
        }

        if (!string.IsNullOrWhiteSpace(userNote))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"User Note: {userNote}");
        }

        sb.AppendLine("Inspect these diagnostic files to diagnose the issue:")
            .AppendLine(CultureInfo.InvariantCulture, $"- Summary: `{summaryPath}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Metadata: `{snapshotJsonPath}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Recent Logs: `{recentLogPath}`");

        foreach (var stored in recentRuns)
        {
            var copiedRunPath = Path.Combine(bundleDirectory, "runs", Path.GetFileName(stored.FilePath));
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"- AI Run (`{stored.Record.DiagnosticRunId}`, {stored.Record.Status}): `{copiedRunPath}`");
        }

        foreach (var stateFile in linkedStateFiles)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Linked State: `{stateFile}`");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatTargetSummary(DiagnosticUiContext uiContext)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(uiContext.BreadcrumbPath))
        {
            parts.Add(uiContext.BreadcrumbPath);
        }
        else if (!string.IsNullOrWhiteSpace(uiContext.ProjectName))
        {
            parts.Add(uiContext.ProjectName);
        }
        else if (!string.IsNullOrWhiteSpace(uiContext.WorkspaceTitle))
        {
            parts.Add(uiContext.WorkspaceTitle);
        }

        if (!string.IsNullOrWhiteSpace(uiContext.ActiveSurface))
        {
            var surface = string.IsNullOrWhiteSpace(uiContext.ActiveSubTab)
                ? uiContext.ActiveSurface
                : $"{uiContext.ActiveSurface} ({uiContext.ActiveSubTab})";
            parts.Add(surface);
        }

        var obj = FormatTargetObject(uiContext);
        if (!string.IsNullOrWhiteSpace(obj))
        {
            parts.Add(obj);
        }

        return string.Join(" · ", parts);
    }

    private static string? FormatWorkspace(DiagnosticUiContext uiContext)
    {
        if (string.IsNullOrWhiteSpace(uiContext.WorkspaceTitle) && string.IsNullOrWhiteSpace(uiContext.WorkspaceRoot))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(uiContext.WorkspaceRoot)
            ? uiContext.WorkspaceTitle
            : $"{uiContext.WorkspaceTitle ?? "Workspace"} (`{uiContext.WorkspaceRoot}`)";
    }

    private static string? FormatSurface(DiagnosticUiContext uiContext)
    {
        if (string.IsNullOrWhiteSpace(uiContext.ActiveSurface))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(uiContext.ActiveSubTab)
            ? uiContext.ActiveSurface
            : $"{uiContext.ActiveSurface} / {uiContext.ActiveSubTab}";
    }

    private static string? FormatTargetObject(DiagnosticUiContext uiContext)
    {
        if (string.IsNullOrWhiteSpace(uiContext.ObjectReference)
            && string.IsNullOrWhiteSpace(uiContext.ObjectKind)
            && uiContext.ObjectId is null)
        {
            return null;
        }

        var label = !string.IsNullOrWhiteSpace(uiContext.ObjectReference)
            ? uiContext.ObjectReference
            : $"{uiContext.ObjectKind} {uiContext.ObjectId}".Trim();
        return string.IsNullOrWhiteSpace(uiContext.ObjectTitle)
            ? label
            : $"{label}: {uiContext.ObjectTitle}";
    }

    private static void AppendContextRow(StringBuilder sb, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"- **{label}**: {value}");
    }

    private static string EscapeTableCell(string value)
    {
        return value.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Captured diagnostic snapshot {SnapshotId} ({Category}): {AiRunCount} AI runs, {LogLines} log lines, {StateFiles} state files.")]
    private static partial void LogSnapshotCaptured(
        ILogger logger,
        string snapshotId,
        string category,
        int aiRunCount,
        int logLines,
        int stateFiles);
}