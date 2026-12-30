// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionAnalysis.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Application.Issues;

internal static class IssueDefinitionAnalysis
{
    internal static string Digest(IssueDefinition definition)
    {
        return Digest(JsonSerializer.Serialize(definition, IssueDefinitionJsonContext.Default.IssueDefinition));
    }

    internal static IssueDefinition Create(ManagedIssue issue, ObservedIssue source, IssueDefinitionDraft draft,
        IssueDefinitionProvenance provenance)
    {
        if (draft.Requirements?.Any(item => item is null || string.IsNullOrWhiteSpace(item.Id)
                || string.IsNullOrWhiteSpace(item.Text) || !Enum.IsDefined(item.Kind)) != false
            || draft.Requirements.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != draft.Requirements.Count
            || draft.AcceptanceCriteria?.Any(item => item is null
                || string.IsNullOrWhiteSpace(item.RequirementId) || string.IsNullOrWhiteSpace(item.Id)) != false)
        {
            throw new InvalidDataException("The Issue analyst returned malformed requirement or criterion identities.");
        }

        var previous = (issue.Current?.Requirements ?? []).Concat(issue.Definitions.SelectMany(item => item.Requirements)).ToArray();
        var requirements = new List<SourceRequirement>();
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var requirement in draft.Requirements)
        {
            var target = requirement.TargetBranch ?? provenance.Branch;
            var identity = Identity(requirement.Text, target, requirement.Kind);
            var id = previous.FirstOrDefault(item => Identity(item.Text, item.TargetBranch, item.Kind) == identity)?.Id
                ?? "r-" + Digest(identity);
            keys.Add(requirement.Id, id);
            requirements.Add(requirement with { Id = id, TargetBranch = target, });
        }

        var criteria = draft.AcceptanceCriteria.Select(item =>
        {
            if (!keys.TryGetValue(item.RequirementId, out var id))
            {
                throw new InvalidDataException("An Issue acceptance criterion references an unknown requirement.");
            }

            return item with
            {
                RequirementId = id,
                Id = "c-" + Digest(FormattableString.Invariant($"{id}|{TaskAdmission.Normalize(item.Outcome)}|{item.Kind}")),
            };
        }).ToArray();

        var definition = new IssueDefinition(issue.Id, issue.Definitions.Count + 1, source.Reference, draft.Title, draft.Objective,
            draft.Background, draft.Scope, draft.Constraints, requirements, criteria, draft.OpenQuestions, provenance, draft.NoTaskReason);
        Validate(definition);
        return definition;
    }

    internal static IssueDefinition Import(ManagedIssue issue, ObservedIssue source, RequirementInventory inventory,
        in DateTimeOffset now, NativeIssueDiscussion? discussion = null)
    {
        var branch = inventory.Requirements[0].TargetBranch
            ?? throw new InvalidDataException("An established requirement lacks its target branch.");
        var provenance = new IssueDefinitionProvenance(now, branch, null, null, null, null, null, null, [], true)
        { LegacyInventoryDigest = VerifiedTaskAdmission.InventoryDigest(inventory), Discussion = discussion, };
        var criteria = inventory.Requirements.Select(item => new IssueDefinitionCriterion("c-" + Digest(item.Id), item.Id,
            item.Text, "Retain the original Task acceptance and verification evidence.", item.Kind)).ToArray();
        var definition = new IssueDefinition(issue.Id, issue.Definitions.Count + 1, source.Reference, source.Issue.Title,
            source.Issue.Title,
            source.Issue.Body ?? "", inventory.Requirements.Select(item => item.Text).ToArray(), [],
            inventory.Requirements, criteria, [], provenance);
        Validate(definition);
        return definition;
    }

    internal static void Validate(IssueDefinition definition)
    {
        if (definition.IssueId <= 0 || definition.Version <= 0 || definition.Source is null || string.IsNullOrWhiteSpace(definition.Title)
            || string.IsNullOrWhiteSpace(definition.Objective) || definition.Background is null
            || !ValidText(definition.Scope) || !ValidText(definition.Constraints) || !ValidText(definition.OpenQuestions)
            || definition.Requirements is null || definition.AcceptanceCriteria is null
            || (definition.NoTaskReason is null
                ? definition.Requirements.Count == 0 && definition.OpenQuestions.Count == 0
                : string.IsNullOrWhiteSpace(definition.NoTaskReason) || definition.Requirements.Count > 0
                    || definition.OpenQuestions.Count > 0 || definition.AcceptanceCriteria.Count > 0)
            || !ValidProvenance(definition.Provenance)
            || (definition.Provenance.Imported
                && definition.Provenance.LegacyInventoryDigest != VerifiedTaskAdmission.InventoryDigest(definition.Inventory)))
        {
            throw new InvalidDataException("The Issue Definition is incomplete.");
        }

        if (definition.Requirements.Count > 0)
        {
            TaskProjectData.ValidateRequirements(definition.Requirements);
        }

        if (definition.Provenance.Discussion is { } discussion)
        {
            IssueDiscussionEvidence.Validate(discussion, definition.Source);
        }

        var requirements = definition.Requirements.ToDictionary(item => item.Id, StringComparer.Ordinal);
        if (definition.AcceptanceCriteria.Any(item => item is null || string.IsNullOrWhiteSpace(item.Id)
                || string.IsNullOrWhiteSpace(item.RequirementId) || string.IsNullOrWhiteSpace(item.Outcome)
                || string.IsNullOrWhiteSpace(item.Proof) || !requirements.TryGetValue(item.RequirementId, out var requirement)
                || requirement.Kind != item.Kind)
            || definition.AcceptanceCriteria.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count()
                != definition.AcceptanceCriteria.Count
            || definition.Requirements.Any(item => definition.AcceptanceCriteria.All(criterion => criterion.RequirementId != item.Id)))
        {
            throw new InvalidDataException("Issue acceptance criteria do not cover the identified requirements.");
        }
    }

    private static bool ValidProvenance(IssueDefinitionProvenance provenance)
    {
        return provenance is not null && provenance.CreatedAt != default && !string.IsNullOrWhiteSpace(provenance.Branch)
            && provenance.ToolCalls is not null
            && (provenance.Imported || (provenance.Runtime is not null
                && !string.IsNullOrWhiteSpace(provenance.TargetRevision) && !string.IsNullOrWhiteSpace(provenance.ContextDigest)));
    }

    private static bool ValidText(IReadOnlyList<string>? text)
    {
        return text?.Any(string.IsNullOrWhiteSpace) == false;
    }

    private static string Identity(string text, string? branch, TaskCriterionKind kind)
    {
        return FormattableString.Invariant($"{kind}|{branch}|{TaskAdmission.Normalize(text)}");
    }

    private static string Digest(string text)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}