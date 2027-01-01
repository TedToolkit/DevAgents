// -----------------------------------------------------------------------
// <copyright file="ManagedProjectData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

public sealed record ManagedProjectData(int SchemaVersion, Guid ProjectStateId, RepositoryIdentity Project, long Revision,
    int LastIssueId, int LastReviewId, IReadOnlyList<ManagedIssue> Issues, IReadOnlyList<ManagedReview> Reviews)
{
    public static ManagedProjectData Empty(in Guid projectStateId, RepositoryIdentity project)
    {
        return new(1, projectStateId, project, 0, 0, 0, [], []);
    }

    public ManagedProjectData ObserveIssues(IEnumerable<ObservedIssue> observed)
    {
        var issues = Issues.ToDictionary(item => item.Source.Issue.Id);
        var lastId = LastIssueId;
        foreach (var source in observed.OrderBy(item => item.Issue.Number).ThenBy(item => item.Issue.Id))
        {
            ValidateSource(source, Project);
            if (!issues.TryGetValue(source.Issue.Id, out var existing))
            {
                issues.Add(source.Issue.Id, new(checked(++lastId), [source,], []));
                continue;
            }

            if (existing.Source.Reference == source.Reference)
            {
                issues[source.Issue.Id] = existing with
                {
                    Observations = existing.Observations.Select(item => item.Reference == source.Reference ? source : item).ToArray(),
                };
            }
            else
            {
                var known = existing.Observations.Any(item => item.Reference == source.Reference);
                if (source.Issue.UpdatedAt > existing.Source.Issue.UpdatedAt
                    || (!known && source.Issue.UpdatedAt == existing.Source.Issue.UpdatedAt))
                {
                    issues[source.Issue.Id] = existing with
                    {
                        Observations = known ? existing.Observations.Select(item => item.Reference == source.Reference ? source : item)
                            .ToArray()
                            : [.. existing.Observations, source,],
                        CurrentSource = source.Reference,
                        Discussion = null,
                        Diagnostic = null,
                    };
                }
            }
        }

        return this with { LastIssueId = lastId, Issues = issues.Values.OrderBy(item => item.Id).ToArray(), };
    }

    public ManagedProjectData ImportObservation(ObservedIssue source)
    {
        ValidateSource(source, Project);
        var issue = Issues.SingleOrDefault(item => item.Source.Issue.Id == source.Issue.Id);
        if (issue is null)
        {
            return ObserveIssues([source,]);
        }

        return issue.Observations.Any(item => item.Reference == source.Reference) ? this : WithIssue(issue with
        {
            Observations = [.. issue.Observations, source,],
            CurrentSource = issue.Source.Reference,
        });
    }

    public ManagedProjectData ObserveReview(long nativeId, int nativeNumber, Uri nativeUrl, string candidateRevision)
    {
        var current = Reviews.SingleOrDefault(item => item.NativeId == nativeId);
        if (current is null)
        {
            var id = checked(LastReviewId + 1);
            var created = new ManagedReview(id, nativeId, nativeNumber, nativeUrl, [candidateRevision,]);
            return this with { LastReviewId = id, Reviews = [.. Reviews, created,], };
        }

        var updated = current with
        {
            NativeNumber = nativeNumber,
            NativeUrl = nativeUrl,
            CandidateRevisions = current.CurrentCandidateRevision == candidateRevision
                ? current.CandidateRevisions : [.. current.CandidateRevisions, candidateRevision,],
        };
        return this with { Reviews = Reviews.Select(item => item.Id == current.Id ? updated : item).ToArray(), };
    }

    public ManagedProjectData WithIssue(ManagedIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (Issues.All(item => item.Id != issue.Id || item.Source.Issue.Id != issue.Source.Issue.Id))
        {
            throw new InvalidOperationException("The managed Issue identity changed.");
        }

        return this with { Issues = Issues.Select(item => item.Id == issue.Id ? issue : item).ToArray(), };
    }

    public void ValidateTransition(ManagedProjectData previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        if (LastIssueId >= previous.LastIssueId && LastReviewId >= previous.LastReviewId
            && previous.Issues.All(PreservesIssue) && previous.Reviews.All(PreservesReview)
            && Issues.All(item => item.Id > previous.LastIssueId || previous.Issues.Any(old => old.Id == item.Id))
            && Reviews.All(item => item.Id > previous.LastReviewId || previous.Reviews.Any(old => old.Id == item.Id)))
        {
            return;
        }

        throw new InvalidOperationException("Managed Project identities and historical revisions cannot be rewritten.");
    }

    private bool PreservesIssue(ManagedIssue previous)
    {
        if (Issues.SingleOrDefault(item => item.Id == previous.Id) is not { } current)
        {
            return false;
        }

        Lifecycle.Analyze(previous, current);
        return current.Source.Issue.Id == previous.Source.Issue.Id
            && previous.Observations.Select(item => item.Reference).SequenceEqual(
                current.Observations.Take(previous.Observations.Count).Select(item => item.Reference))
            && previous.Definitions.Select(IssueDefinitionAnalysis.Digest).SequenceEqual(
                current.Definitions.Take(previous.Definitions.Count).Select(IssueDefinitionAnalysis.Digest))
            && (previous.AnnotationHistory ?? []).SequenceEqual((current.AnnotationHistory ?? [])
                .Take(previous.AnnotationHistory?.Count ?? 0));
    }

    private bool PreservesReview(ManagedReview previous)
    {
        return Reviews.SingleOrDefault(item => item.Id == previous.Id) is { } current && current.NativeId == previous.NativeId
            && previous.CandidateRevisions.SequenceEqual(current.CandidateRevisions.Take(previous.CandidateRevisions.Count));
    }

    public void Validate(in Guid projectStateId, RepositoryIdentity project)
    {
        if (SchemaVersion != 1 || ProjectStateId != projectStateId || ProjectStateId == Guid.Empty || Project != project
            || Project.RepositoryId <= 0 || !Project.ApiBaseUri.IsAbsoluteUri || Revision < 0
            || LastIssueId < 0 || LastReviewId < 0 || Issues is null || Reviews is null
            || Issues.Any(item => item is null || item.Id <= 0 || item.Id > LastIssueId || item.Observations is not { Count: > 0, }
                || item.Definitions is null)
            || Reviews.Any(item => item is null || item.Id <= 0 || item.Id > LastReviewId || item.NativeId <= 0
                || item.NativeNumber <= 0 || item.NativeUrl?.IsAbsoluteUri != true
                || item.CandidateRevisions is not { Count: > 0, } || item.CandidateRevisions.Any(string.IsNullOrWhiteSpace)
                || item.CandidateRevisions.Zip(item.CandidateRevisions.Skip(1)).Any(pair => pair.First == pair.Second))
            || Issues.Select(item => item.Id).Distinct().Count() != Issues.Count
            || Reviews.Select(item => item.Id).Distinct().Count() != Reviews.Count
            || Reviews.Select(item => item.NativeId).Distinct().Count() != Reviews.Count)
        {
            throw new InvalidDataException("Managed Project object state is invalid.");
        }

        foreach (var issue in Issues)
        {
            ValidateIssue(issue, project);
        }

        if (Issues.Select(item => item.Source.Issue.Id).Distinct().Count() != Issues.Count)
        {
            throw new InvalidDataException("A native Issue has more than one managed identity.");
        }
    }

    private static void ValidateIssue(ManagedIssue issue, RepositoryIdentity project)
    {
        foreach (var source in issue.Observations)
        {
            ValidateSource(source, project);
        }

        if (issue.Definitions.Any(definition => definition is null)
            || (issue.CurrentSource is { } current && issue.Observations.All(item => item.Reference != current))
            || (issue.CurrentDefinitionVersion is { } version && issue.Definitions.All(item => item.Version != version))
            || issue.Observations.Any(item => item.Issue.Id != issue.Source.Issue.Id)
            || issue.Observations.Select(item => item.Reference).Distinct().Count() != issue.Observations.Count
            || !issue.Definitions.Select(item => item.Version).SequenceEqual(Enumerable.Range(1, issue.Definitions.Count)))
        {
            throw new InvalidDataException("Managed Issue observation or definition history is invalid.");
        }

        ValidateAnnotations(issue.AnnotationHistory ?? [], issue.Observations);
        foreach (var definition in issue.Definitions)
        {
            if (definition.IssueId != issue.Id || issue.Observations.All(item => item.Reference != definition.Source)
                || (definition.Provenance?.Annotation is { } annotation && issue.AnnotationHistory?.Contains(annotation) != true))
            {
                throw new InvalidDataException("An Issue Definition has an unknown observed revision.");
            }

            IssueDefinitionAnalysis.Validate(definition);
        }

        if (issue.Discussion is not { } discussion)
        {
            return;
        }

        IssueDiscussionEvidence.Validate(discussion, issue.Source.Reference);
    }

    internal static bool IsValidAnnotation(IssueAnnotation annotation)
    {
        return annotation is { Revision: > 0, Markdown: not null, } && annotation.SavedAt != default
            && (annotation.Comments is not { } comments || (!comments.Any(comment => comment is null || comment.Id == Guid.Empty
                || string.IsNullOrWhiteSpace(comment.SourceRevision) || string.IsNullOrWhiteSpace(comment.Quote)
                || comment.TextOffset is < 0
                || string.IsNullOrWhiteSpace(comment.Markdown))
                && comments.Select(comment => comment.Id).Distinct().Count() == comments.Count));
    }

    private static void ValidateAnnotations(IReadOnlyList<IssueAnnotation> annotations, IReadOnlyList<ObservedIssue> observations)
    {
        if (!annotations.Any(item => item is null || !IsValidAnnotation(item)
                || (item.Comments ?? []).Any(comment => observations.All(source => source.Revision != comment.SourceRevision)))
            && annotations.Select(item => item.Revision).SequenceEqual(Enumerable.Range(1, annotations.Count))
            && (annotations.Count == 0 || !string.IsNullOrWhiteSpace(annotations[0].Markdown) || annotations[0].Comments is { Count: > 0, })
            && !annotations.Zip(annotations.Skip(1)).Any(pair => pair.First.HasSameContent(pair.Second.Markdown, pair.Second.Comments)))
        {
            return;
        }

        throw new InvalidDataException("Managed Issue annotation history is invalid.");
    }

    private static void ValidateSource(ObservedIssue source, RepositoryIdentity project)
    {
        if (source?.Issue is { Id: > 0, Number: > 0, } issue && !string.IsNullOrWhiteSpace(issue.Title)
            && issue.Url is { IsAbsoluteUri: true, } && issue.Assignees?.All(item => item is not null) == true
            && issue.Labels?.All(item => item is not null) == true
            && source.Revision == IssueIntake.Revision(issue, project.RepositoryId))
        {
            return;
        }

        throw new InvalidDataException("A managed Issue source snapshot is invalid.");
    }
}