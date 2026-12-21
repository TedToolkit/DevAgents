// -----------------------------------------------------------------------
// <copyright file="ManagedIssueTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Application.Workspaces;
using TedToolkit.DevAgents.Infrastructure.Issues;
using TedToolkit.DevAgents.Infrastructure.Tasks;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ManagedIssueTests
{
    private static readonly string[] _candidates = ["candidate-a", "candidate-b",];

    [Test]
    public async Task CompleteSynchronizationAllocatesManagedIdentitiesBeforeIssueDetailIsReadAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new ManagedProjectStore();
        using var service = new WorkspaceService(fixture.Store, fixture, [fixture, fixture.GitLabProvider,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, managedObjects: store);
        await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var project = await service.RegisterAsync(fixture.Checkout, "origin", service.State.Connections[0].Connection.Id, false,
            CancellationToken.None).ConfigureAwait(false);
        var registration = service.State.Projects.Single().Registration;
        var claim = await store.ClaimAsync(registration.ProjectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            await Assert.That(claim.Data.Issues.Single().Id).IsEqualTo(1);
            await Assert.That(claim.Data.Issues.Single().Discussion).IsNull();
        }

        fixture.Issues = [fixture.Issues[0], fixture.Issues[0] with { Id = 93, Number = 2, },];
        await service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var reopened = await store.ClaimAsync(registration.ProjectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (reopened.ConfigureAwait(false))
        {
            await Assert.That(reopened.Data.Issues.Single(item => item.Source.Issue.Id == 91).Reference).IsEqualTo("#1");
            await Assert.That(reopened.Data.Issues.Single(item => item.Source.Issue.Id == 93).Reference).IsEqualTo("#2");
        }
    }

    [Test]
    public async Task PersistsIndependentIssueAndReviewSequencesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var reads = await Task.WhenAll(service.ReadAsync(project, CancellationToken.None),
            service.ReadAsync(project, CancellationToken.None)).ConfigureAwait(false);
        await Assert.That(reads[0].Single().Reference).IsEqualTo("#1");
        await Assert.That(reads[1].Single().Id).IsEqualTo(reads[0].Single().Id);

        var url = new Uri("https://github.com/owner/repo/pull/14");
        var reviews = await Task.WhenAll(
            service.ObserveReviewAsync(project, 1001, 14, url, "candidate-a", CancellationToken.None),
            service.ObserveReviewAsync(project, 1001, 14, url, "candidate-a", CancellationToken.None)).ConfigureAwait(false);
        await Assert.That(reviews[0].Reference).IsEqualTo("!1");
        await Assert.That(reviews[1].Id).IsEqualTo(reviews[0].Id);
        var updated = await service.ObserveReviewAsync(project, 1001, 17, url, "candidate-b", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(updated.Id).IsEqualTo(reviews[0].Id);
        await Assert.That(updated.CandidateRevisions).IsEquivalentTo(_candidates);
        var reverted = await service.ObserveReviewAsync(project, 1001, 17, url, "candidate-a", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(reverted.Id).IsEqualTo(reviews[0].Id);
        await Assert.That(reverted.CurrentCandidateRevision).IsEqualTo("candidate-a");
        await Assert.That(reverted.CandidateRevisions.Count).IsEqualTo(3);

        fixture.Issues = [fixture.Issues[0] with { Number = 11, Url = new("https://github.com/owner/repo/issues/11"),
            UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1), },
            fixture.Issues[0] with { Id = 92, Number = 4, },];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var reopened = Service(fixture, runtimeFixture, runtime);
        var issues = await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(issues.Single(item => item.Source.Issue.Id == 91).Reference).IsEqualTo("#1");
        await Assert.That(issues.Single(item => item.Source.Issue.Id == 92).Reference).IsEqualTo("#2");
        await Assert.That((await reopened.ReadReviewsAsync(project, CancellationToken.None).ConfigureAwait(false)).Single().Id)
            .IsEqualTo(1);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
    }

    [Test]
    public async Task PersistsDefinitionsAndReusesStableRequirementIdentitiesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var issue = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        var analyzed = await service.AnalyzeAsync(project, issue.Id, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(analyzed.AnalysisState).IsEqualTo(ManagedIssueAnalysisState.Ready);
        var first = analyzed.Current!;
        await Assert.That(first.IssueId).IsEqualTo(issue.Id);
        await Assert.That(first.Version).IsEqualTo(1);
        await Assert.That(first.Source).IsEqualTo(issue.Source.Reference);
        await Assert.That(first.Provenance.RunId).IsEqualTo("turn");
        await Assert.That(first.Requirements.Select(item => item.Kind)).IsEquivalentTo(
            new[] { TaskCriterionKind.Outcome, TaskCriterionKind.Frame, });

        var revised = await service.AnalyzeAsync(project, issue.Id, "Clarify the checks.", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(revised.Current!.Version).IsEqualTo(2);
        await Assert.That(revised.Current.Requirements.Select(item => item.Id)).IsEquivalentTo(first.Requirements.Select(item => item.Id));
        await Assert.That(revised.Current.Provenance.Guidance).IsEqualTo("Clarify the checks.");
        var reopened = Service(fixture, runtimeFixture, runtime);
        var read = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(read.Definitions.Count).IsEqualTo(2);
        await Assert.That(IssueDefinitionAnalysis.Digest(read.Definitions[0])).IsEqualTo(IssueDefinitionAnalysis.Digest(first));

        fixture.Issues = [fixture.Issues[0] with { Body = "Changed requirements", UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1), },];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var stale = (await reopened.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(stale.IsStale).IsTrue();
        await Assert.That(stale.Observations.Count).IsEqualTo(2);
        await Assert.That(stale.Current!.Version).IsEqualTo(2);
    }

    [Test]
    public async Task ImportsLegacyInventoryAndFencesAChangedDefinitionLeaseAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var context = await fixture.Service.CaptureTaskContextAsync(project, [source.Reference,], CancellationToken.None)
            .ConfigureAwait(false);
        var inventory = new RequirementInventory(source.Reference, [new("legacy-key", "Implement the result", "main"),]);
        var imported = (await service.EnsureCurrentAsync(context, [inventory,], CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(imported.Provenance.Imported).IsTrue();
        await Assert.That(imported.Provenance.LegacyInventoryDigest).IsEqualTo(VerifiedTaskAdmission.InventoryDigest(inventory));
        await Assert.That(imported.Requirements.Single().Id).IsEqualTo("legacy-key");
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
        var reused = (await service.EnsureCurrentAsync(context, [], CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(IssueDefinitionAnalysis.Digest(reused)).IsEqualTo(IssueDefinitionAnalysis.Digest(imported));

        var lease = await service.ClaimCurrentAsync(context, [imported,], CancellationToken.None).ConfigureAwait(false);
        await lease.DisposeAsync().ConfigureAwait(false);
        var revised = await service.AnalyzeAsync(project, imported.IssueId, "Add verification details.", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(revised.Current!.Version).IsEqualTo(2);
        await Assert.That(revised.Current.Requirements[0].Id).IsEqualTo("legacy-key");
        await Assert.That(async () =>
        {
            var stale = await service.ClaimCurrentAsync(context, [imported,], CancellationToken.None).ConfigureAwait(false);
            await stale.DisposeAsync().ConfigureAwait(false);
        }).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RejectsAnalysisIfNativeSourceChangesDuringTheRunAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var issue = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        runtimeFixture.RunHook = (_, _) =>
        {
            fixture.Issues = [fixture.Issues[0] with
                { Title = "Changed after capture", UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1), },];
            return Task.FromResult(runtimeFixture.Result);
        };
        var failed = await service.AnalyzeAsync(project, issue.Id, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failed.Definitions.Count).IsEqualTo(0);
        await Assert.That(failed.AnalysisState).IsEqualTo(ManagedIssueAnalysisState.Failed);
        await Assert.That(failed.Diagnostic).IsNotNull();
    }

    [Test]
    public async Task PreparationClarificationReanalyzesOnlyOnceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime();
        var resolved = runtimeFixture.Result;
        var incomplete = JsonSerializer.Deserialize(resolved.FinalResponse!, IssueDefinitionJsonContext.Default.IssueDefinitionDraft)!
            with
        { OpenQuestions = ["Which result is expected?",], };
        runtimeFixture.Result = resolved with
        {
            FinalResponse = JsonSerializer.Serialize(incomplete, IssueDefinitionJsonContext.Default.IssueDefinitionDraft),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var context = await fixture.Service.CaptureTaskContextAsync(project, [source.Reference,], CancellationToken.None)
            .ConfigureAwait(false);
        var initial = (await service.EnsureCurrentAsync(context, [], CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(initial.OpenQuestions.Count).IsEqualTo(1);
        runtimeFixture.Result = resolved;
        PreparationClarification[] answers = [new(Guid.NewGuid(), "Use the existing outcome.", DateTimeOffset.UnixEpoch,
            [new(source.Issue.Id, "", "Which result is expected?"),]),];
        var updated = (await service.EnsureCurrentAsync(context, [], CancellationToken.None, answers).ConfigureAwait(false)).Single();
        await Assert.That(updated.Version).IsEqualTo(2);
        await Assert.That(updated.Provenance.Guidance).IsEqualTo("Use the existing outcome.");
        await Assert.That(updated.OpenQuestions.Count).IsEqualTo(0);
        var reused = (await service.EnsureCurrentAsync(context, [], CancellationToken.None, answers).ConfigureAwait(false)).Single();
        await Assert.That(reused.Version).IsEqualTo(2);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(2);
    }

    [Test]
    public async Task OlderCachedObservationCannotReplaceNewerAnalyzedSourceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var original = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        fixture.Issues = [fixture.Issues[0] with { Body = "Changed source", UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1), },];
        var analyzed = await service.AnalyzeAsync(project, original.Id, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(analyzed.Current!.Source).IsNotEqualTo(original.Source.Reference);
        var read = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(read.Source.Reference).IsEqualTo(analyzed.Source.Reference);
        await Assert.That(read.IsStale).IsTrue();
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        read = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(read.IsStale).IsFalse();
        await Assert.That(read.AnalysisState).IsEqualTo(ManagedIssueAnalysisState.Ready);
    }

    [Test]
    public async Task SelectedDiscussionIsBoundAndCommentEditsInvalidateDefinitionsAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [fixture.Issues[0] with { Author = new(55, "reporter"), },];
        fixture.IssueComments = [new(12, new(56, "reviewer"), "Clarify expected behavior.", DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch),];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var original = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(original.Discussion).IsNull();
        await Assert.That(original.Source.Issue.Author!.Login).IsEqualTo("reporter");
        var detail = await service.ReadDetailAsync(project, original.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(detail.Discussion!.IsAvailable).IsTrue();
        await Assert.That(detail.Discussion.Comments.Single().Body).IsEqualTo("Clarify expected behavior.");
        var context = await fixture.Service.CaptureTaskContextAsync(project, [original.Source.Reference,], CancellationToken.None)
            .ConfigureAwait(false);
        var first = (await service.EnsureCurrentAsync(context, [], CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(first.Provenance.Discussion!.Digest).IsEqualTo(detail.Discussion.Digest);
        await Assert.That(runtimeFixture.LastRequest!.Prompt).Contains("Clarify expected behavior.");
        fixture.IssueComments = [fixture.IssueComments[0] with
        {
            Body = "Edited discussion.", UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1),
        },];
        await Assert.That(async () =>
        {
            var lease = await service.ClaimCurrentAsync(context, [first,], CancellationToken.None).ConfigureAwait(false);
            await lease.DisposeAsync().ConfigureAwait(false);
        }).Throws<InvalidOperationException>();
        var changed = await service.ReadDetailAsync(project, original.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(changed.IsStale).IsTrue();
        var revised = (await service.EnsureCurrentAsync(context, [], CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(revised.Version).IsEqualTo(2);
        await Assert.That(revised.Provenance.Discussion!.Digest).IsNotEqualTo(first.Provenance.Discussion.Digest);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(2);
    }

    [Test]
    public async Task ImportsOlderFrozenInventoryWhenDirectPreparationSeesNewerSourceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var legacyRuntime = new RuntimeFixture();
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("legacy-key", "Legacy result"),]),],
            [new("task", "development", "Legacy work", "Legacy result", "Context", ["Scope",], ["Use TDD",],
                [new("criterion", "Verify result", "Run tests"),], "main",
                [new(source.Issue.Id, source.Revision, "legacy-key", ["criterion",]),], [], "Verified change"),], [], [], "Legacy work");
        legacyRuntime.Result = legacyRuntime.Result with
        {
            FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        using var legacy = legacyRuntime.CreateService();
        var store = new TaskProjectStore(Path.Combine(fixture.Root, "task-state"));
        var legacyTasks = new TaskPreparationService(fixture.Service, store, legacyRuntime.CreateWorkflow(legacy), TimeProvider.System);
        var prepared = await legacyTasks.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(prepared.Status).IsEqualTo(PreparationStatus.Prepared);
        var existing = await legacyTasks.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        var inventory = existing.Inventories.Single();
        fixture.Issues = [fixture.Issues[0] with
            { Body = "Newer native requirements", UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(1), },];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var latest = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = CreateRuntime();
        using var runtime = runtimeFixture.CreateService();
        var service = Service(fixture, runtimeFixture, runtime);
        var context = await fixture.Service.CaptureTaskContextAsync(project, [latest.Reference,], CancellationToken.None)
            .ConfigureAwait(false);
        var current = (await service.EnsureCurrentAsync(context, existing.Inventories, CancellationToken.None).ConfigureAwait(false))
            .Single();
        var issue = (await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        var historic = issue.Definitions.Single(item => item.Source == source.Reference);
        await Assert.That(historic.Provenance.Imported).IsTrue();
        await Assert.That(historic.Provenance.LegacyInventoryDigest).IsEqualTo(VerifiedTaskAdmission.InventoryDigest(inventory));
        await Assert.That(issue.Observations.Any(item => item.Reference == source.Reference)).IsTrue();
        await Assert.That(issue.Current!.Source).IsEqualTo(latest.Reference);
        await Assert.That(issue.Current.Version).IsEqualTo(current.Version);
    }

    private static RuntimeFixture CreateRuntime()
    {
        var fixture = new RuntimeFixture();
        var draft = new IssueDefinitionDraft("Title", "Implement the result", "Background", ["Current area",], [],
            [new("outcome", "Implement the result", "main"), new("frame", "Preserve existing behavior", "main", TaskCriterionKind.Frame),],
            [new("c1", "outcome", "New result is observed", "Run the focused test", TaskCriterionKind.Outcome),
                new("c2", "frame", "Existing behavior remains", "Run regression tests", TaskCriterionKind.Frame),], []);
        fixture.Result = fixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(draft, IssueDefinitionJsonContext.Default.IssueDefinitionDraft),
        };
        return fixture;
    }

    private static ManagedIssueService Service(WorkspaceFixture fixture, RuntimeFixture runtimeFixture,
        TedToolkit.DevAgents.Application.Runtimes.RuntimeService runtime)
    {
        return new(fixture.Service, new ManagedProjectStore(), new TaskProjectStore(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
    }
}