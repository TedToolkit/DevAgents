// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.Fallback.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Agents.Evaluators;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskPreparationService
{
    private static bool IsNonRecoverableSecurityOrCancellation(Exception exception, in CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return true;
        }

        return exception.Message.Contains("credential", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<TaskPreparation> EmitFallbackDraftTasksFromWorkspaceAsync(
        ITaskUnitOfWork claim,
        (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection,
        bool queue,
        TaskPreparationGranularity granularity,
        string failureReason,
        CancellationToken cancellationToken)
    {
        var observation = workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == project);
        var defaultBranch = string.IsNullOrWhiteSpace(observation?.Registration.LastKnownDefaultBranch)
            ? "main"
            : observation.Registration.LastKnownDefaultBranch;
        var matchedIssues = new List<ObservedIssue>();
        foreach (var item in selection)
        {
            var found = observation?.Issues.Issues.FirstOrDefault(issue => issue.Issue.Id == item.IssueId)
                ?? claim.Data.IssueSnapshots.FirstOrDefault(issue => issue.Issue.Id == item.IssueId);
            if (found is not null)
            {
                matchedIssues.Add(found);
            }
        }

        if (matchedIssues.Count == 0)
        {
            throw new InvalidOperationException(failureReason);
        }

        var refs = matchedIssues.Select(item => item.Reference).ToArray();
        var dataWithSnapshots = claim.Data.WithIssueSnapshots(matchedIssues);
        var preparation = new TaskPreparation(
            Guid.NewGuid(),
            refs,
            defaultBranch,
            queue,
            PreparationStatus.NeedsInput,
            [],
            [],
            [],
            failureReason,
            null,
            Granularity: granularity,
            OutputLanguage: ResolveProjectOutputLanguage(project).CultureTag);
        var drafts = matchedIssues.Select(issue =>
            BuildIssueFallbackDraft(issue, defaultBranch, "prepare-draft", failureReason, null)).ToArray();
        var scope = new ChatContext(location.ProjectStateId, project);
        var digest = ContextDigest(project.RepositoryId, defaultBranch, "prepare-draft");
        await claim.AdmitAsync(VerifiedTaskAdmission.CreateFallbackDraftTasks(
            dataWithSnapshots, drafts, preparation, scope, digest, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        return claim.Data.Preparations.Single(item => item.Id == preparation.Id);
    }

    private async Task<TaskPreparation> EmitFallbackDraftTasksAsync(
        ITaskUnitOfWork claim,
        TaskWorkspaceContext context,
        TaskPreparation preparation,
        string failureReason,
        string? rawAiResponse,
        IReadOnlyList<PreparationQuestion>? questions,
        CancellationToken cancellationToken)
    {
        var dataWithSnapshots = claim.Data.WithIssueSnapshots(context.Sources);
        var planningRevision = string.IsNullOrWhiteSpace(context.Target.Revision) ? "prepare-draft" : context.Target.Revision;
        var drafts = TrySalvagePartialDrafts(rawAiResponse, context.Target.Branch, planningRevision, failureReason, questions);
        if (drafts.Count == 0)
        {
            drafts = BuildSourceFallbackDrafts(
                context.Sources, preparation.Granularity, context.Target.Branch, planningRevision, failureReason, questions);
        }

        var updatedPrep = preparation with
        {
            Status = PreparationStatus.NeedsInput,
            Diagnostic = failureReason,
            Questions = questions ?? preparation.Questions,
        };
        var scope = new ChatContext(context.Registration.ProjectStateId, context.Registration.Identity);
        var digest = ContextDigest(context.Registration.Identity.RepositoryId, context.Target.Branch, planningRevision);
        await claim.AdmitAsync(VerifiedTaskAdmission.CreateFallbackDraftTasks(
            dataWithSnapshots, drafts, updatedPrep, scope, digest, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        return claim.Data.Preparations.Single(item => item.Id == preparation.Id);
    }

    private static List<TaskDefinition> TrySalvagePartialDrafts(
        string? rawAiResponse,
        string targetBranch,
        string planningRevision,
        string failureReason,
        IReadOnlyList<PreparationQuestion>? questions)
    {
        var drafts = new List<TaskDefinition>();
        var json = StripCodeFence(rawAiResponse);
        if (string.IsNullOrWhiteSpace(json))
        {
            return drafts;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return drafts;
            }

            JsonElement tasksElement = default;
            var hasTasks = (root.TryGetProperty("plan", out var planElement)
                && planElement.ValueKind == JsonValueKind.Object
                && planElement.TryGetProperty("tasks", out tasksElement)
                && tasksElement.ValueKind == JsonValueKind.Array)
                || (root.TryGetProperty("tasks", out tasksElement)
                && tasksElement.ValueKind == JsonValueKind.Array);
            if (!hasTasks)
            {
                return drafts;
            }

            foreach (var item in tasksElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var title = ReadOptionalString(item, "title") ?? "Draft Task (Prepare incomplete)";
                var kind = ReadOptionalString(item, "kind") ?? "Development";
                var objective = ReadOptionalString(item, "objective") ?? "";
                var taskContext = ReadOptionalString(item, "context") ?? "";
                var deliverable = ReadOptionalString(item, "deliverable") ?? "";
                var scope = ReadOptionalStringList(item, "scope");
                var constraints = ReadOptionalStringList(item, "constraints");
                var criteria = ReadOptionalCriteria(item);
                var existingItems = ReadOptionalConfirmationItems(item);

                var draft = new TaskDefinition(
                    1,
                    kind,
                    title,
                    objective,
                    taskContext,
                    scope,
                    constraints,
                    criteria,
                    targetBranch,
                    planningRevision,
                    [],
                    [],
                    deliverable,
                    IsManual: true);
                var mergedItems = MergeConfirmationItems(
                    draft, failureReason, existingItems, questions, sourceIssueId: null);
                drafts.Add(draft with { ConfirmationItems = mergedItems, });
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return drafts;
    }

    private static List<TaskDefinition> BuildSourceFallbackDrafts(
        IReadOnlyList<ObservedIssue> sources,
        TaskPreparationGranularity granularity,
        string targetBranch,
        string planningRevision,
        string failureReason,
        IReadOnlyList<PreparationQuestion>? questions)
    {
        if (granularity == TaskPreparationGranularity.MergeIntoOne && sources.Count > 1)
        {
            var title = string.Join(" + ", sources.Select(item => $"#{item.Issue.Number} {item.Issue.Title}"));
            if (title.Length > 120)
            {
                title = $"{sources[0].Issue.Title} (+{sources.Count - 1} issues)";
            }

            var contextText = string.Join("\n\n", sources.Select(FormatIssueSummary));
            var draft = new TaskDefinition(
                1,
                "Development",
                title,
                "",
                contextText,
                [],
                [],
                [],
                targetBranch,
                planningRevision,
                [],
                [],
                "",
                IsManual: true);
            var mergedItems = MergeConfirmationItems(
                draft, failureReason, [], questions, sources[0].Issue.Id);
            return [draft with { ConfirmationItems = mergedItems, },];
        }

        return sources.Select(issue =>
        {
            var issueQuestions = questions?.Where(q => q.IssueId == issue.Issue.Id).ToArray();
            return BuildIssueFallbackDraft(issue, targetBranch, planningRevision, failureReason, issueQuestions);
        }).ToList();
    }

    private static TaskDefinition BuildIssueFallbackDraft(
        ObservedIssue source,
        string targetBranch,
        string planningRevision,
        string failureReason,
        IReadOnlyList<PreparationQuestion>? questions)
    {
        var title = string.IsNullOrWhiteSpace(source.Issue.Title)
            ? $"Issue #{source.Issue.Number}"
            : source.Issue.Title.Trim();
        var contextText = FormatIssueSummary(source);
        var draft = new TaskDefinition(
            1,
            "Development",
            title,
            "",
            contextText,
            [],
            [],
            [],
            targetBranch,
            planningRevision,
            [],
            [],
            "",
            IsManual: true);
        var mergedItems = MergeConfirmationItems(draft, failureReason, [], questions, source.Issue.Id);
        return draft with { ConfirmationItems = mergedItems, };
    }

    private static string FormatIssueSummary(ObservedIssue source)
    {
        var body = string.IsNullOrWhiteSpace(source.Issue.Body)
            ? "(No issue description provided.)"
            : source.Issue.Body.Trim();
        if (body.Length > 1200)
        {
            body = $"{body[..1200]}…";
        }

        return $"Source Issue #{source.Issue.Number}: {source.Issue.Title}\n{source.Issue.Url}\n\n{body}";
    }

    private static TaskConfirmationItem[] MergeConfirmationItems(
        TaskDefinition draft,
        string failureReason,
        IReadOnlyList<TaskConfirmationItem> salvagedItems,
        IReadOnlyList<PreparationQuestion>? questions,
        long? sourceIssueId)
    {
        var items = new List<TaskConfirmationItem>();
        if (!string.IsNullOrWhiteSpace(failureReason))
        {
            items.Add(new(
                $"Prepare could not finalize automatically: {failureReason}",
                "Review the flagged sections below, edit as needed, and confirm before queueing.",
                InferAffectedArea(failureReason),
                sourceIssueId));
        }

        if (questions is { Count: > 0, })
        {
            foreach (var question in questions)
            {
                items.Add(new(
                    question.Question,
                    "Clarify and update the affected section, then confirm or re-validate.",
                    InferAffectedArea(question.Question),
                    question.IssueId));
            }
        }

        items.AddRange(salvagedItems);
        var completeness = TaskCompletenessEvaluator.EvaluateDeterministic(draft);
        items.AddRange(completeness.Issues);

        var seen = new HashSet<(string Area, string Question)>();
        var deduplicated = new List<TaskConfirmationItem>(items.Count);
        foreach (var item in items)
        {
            var area = string.IsNullOrWhiteSpace(item.AffectedArea) ? nameof(TaskDefinition.Objective) : item.AffectedArea;
            if (seen.Add((area, item.Question)))
            {
                deduplicated.Add(item with { AffectedArea = area, });
            }
        }

        return deduplicated.ToArray();
    }

    private static string InferAffectedArea(string text)
    {
        if (text.Contains("branch", StringComparison.OrdinalIgnoreCase)
            || text.Contains("target", StringComparison.OrdinalIgnoreCase))
        {
            return nameof(TaskDefinition.TargetBranch);
        }

        if (text.Contains("criteria", StringComparison.OrdinalIgnoreCase)
            || text.Contains("criterion", StringComparison.OrdinalIgnoreCase)
            || text.Contains("proof", StringComparison.OrdinalIgnoreCase)
            || text.Contains("coverage", StringComparison.OrdinalIgnoreCase))
        {
            return nameof(TaskDefinition.AcceptanceCriteria);
        }

        if (text.Contains("scope", StringComparison.OrdinalIgnoreCase)
            || text.Contains("file", StringComparison.OrdinalIgnoreCase))
        {
            return nameof(TaskDefinition.Scope);
        }

        if (text.Contains("deliverable", StringComparison.OrdinalIgnoreCase))
        {
            return nameof(TaskDefinition.Deliverable);
        }

        if (text.Contains("constraint", StringComparison.OrdinalIgnoreCase))
        {
            return nameof(TaskDefinition.Constraints);
        }

        return nameof(TaskDefinition.Objective);
    }

    private static string StripCodeFence(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        var trimmed = raw.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstNewLine = trimmed.IndexOf('\n', StringComparison.Ordinal);
        if (firstNewLine < 0)
        {
            return trimmed;
        }

        var inner = trimmed[(firstNewLine + 1)..];
        var lastFence = inner.LastIndexOf("```", StringComparison.Ordinal);
        return lastFence >= 0 ? inner[..lastFence].Trim() : inner.Trim();
    }

    private static string? ReadOptionalString(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim()
            : null;
    }

    private static string[] ReadOptionalStringList(in JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text && !string.IsNullOrWhiteSpace(text))
            {
                list.Add(text.Trim());
            }
        }

        return list.ToArray();
    }

    private static TaskCriterion[] ReadOptionalCriteria(in JsonElement element)
    {
        if (!element.TryGetProperty("acceptanceCriteria", out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TaskCriterion>();
        }

        var criteria = new List<TaskCriterion>();
        var index = 1;
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = ReadOptionalString(item, "id") ?? $"AC-{index}";
            var outcome = ReadOptionalString(item, "outcome") ?? "";
            var proof = ReadOptionalString(item, "proof") ?? "";
            var kindText = ReadOptionalString(item, "kind");
            var kind = string.Equals(kindText, nameof(TaskCriterionKind.Frame), StringComparison.OrdinalIgnoreCase)
                ? TaskCriterionKind.Frame
                : TaskCriterionKind.Outcome;
            criteria.Add(new(id, outcome, proof, kind));
            index++;
        }

        return criteria.ToArray();
    }

    private static TaskConfirmationItem[] ReadOptionalConfirmationItems(in JsonElement element)
    {
        if (!element.TryGetProperty("confirmationItems", out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TaskConfirmationItem>();
        }

        var items = new List<TaskConfirmationItem>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var question = ReadOptionalString(item, "question");
            if (string.IsNullOrWhiteSpace(question))
            {
                continue;
            }

            var assumption = ReadOptionalString(item, "defaultAssumption");
            var area = ReadOptionalString(item, "affectedArea");
            long? issueId = item.TryGetProperty("sourceIssueId", out var idProp) && idProp.TryGetInt64(out var parsedId)
                ? parsedId
                : null;
            items.Add(new(question, assumption, area, issueId));
        }

        return items.ToArray();
    }

    private static string ContextDigest(long repositoryId, string targetBranch, string planningRevision)
    {
        return Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{repositoryId}|{targetBranch}|{planningRevision}")));
    }
}