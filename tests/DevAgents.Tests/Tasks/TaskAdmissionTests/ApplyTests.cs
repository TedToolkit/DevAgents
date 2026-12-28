// -----------------------------------------------------------------------
// <copyright file="ApplyTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Tasks;

namespace DevAgents.Tests.TaskAdmissionTests;

internal sealed class ApplyTests
{
    private static readonly RepositoryIdentity _project = new(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);

    private static readonly Dictionary<string, string> _targets = new() { ["development"] = new('a', 40), };

    /// <summary>
    /// One native Issue can produce several independent Tasks with its exact source revision.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task SplitsIndependentRequirementsAsync()
    {
        var source = Source(10);
        var preparation = Prepare([source,]);
        var proposal = Plan([source,],
            [Delivery("first", source, "r1", "One"), Delivery("second", source, "r2", "Two"),]);
        var applied = Apply(Empty(), preparation, proposal, _targets);
        await Assert.That(applied.Tasks.Count).IsEqualTo(2);
        await Assert.That(applied.Tasks[0].Reference).IsEqualTo("&1");
        await Assert.That(applied.Tasks[1].Reference).IsEqualTo("&2");
        await Assert.That(applied.Tasks.Select(task => task.Id).Distinct().Count()).IsEqualTo(2);
        await Assert.That(applied.Tasks.All(task => task.Current.Sources[0].Source.Revision == source.Revision)).IsTrue();
        await Assert.That(applied.Tasks.All(task => task.QueueOrder is null)).IsTrue();
        await Assert.That(applied.Inventories[0].Requirements.Count).IsEqualTo(2);
    }

    [Test]
    public async Task TaskAllocationRetainsHighWaterAfterUnavailableIdentifiersAsync()
    {
        var source = Source(10);
        var result = Apply(Empty() with { TaskHighWater = 7, }, Prepare([source,]),
            Plan([source,], [Delivery("first", source, "r1", "One"),]), _targets);
        await Assert.That(result.Tasks.Single().Id).IsEqualTo(8);
        await Assert.That(result.TaskHighWater).IsEqualTo(8);
        await Assert.That(result.Tasks.Single().LegacyId).IsNull();
    }

    /// <summary>
    /// Two allocations of the same source requirement cannot create separate Tasks.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectsDuplicateCoverageAsync()
    {
        var source = Source(10);
        var preparation = Prepare([source,]);
        var proposal = Plan([source,],
            [Delivery("first", source, "r1", "One"), Delivery("second", source, "r1", "Two"),]);
        await Assert.That(() => Apply(Empty(), preparation, proposal, _targets))
            .Throws<InvalidDataException>();
    }

    /// <summary>
    /// Equivalent requirements from distinct native Issues reuse a stable Task identity with a new source revision.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ReusesExistingDeliveryAsync()
    {
        var first = Source(10);
        var second = Source(11);
        var prior = Apply(Empty(), Prepare([first,]), Plan([first,],
            [Delivery("first", first, "r1", "One"),]), _targets);
        var task = prior.Tasks.Single();
        var criterion = task.Current.AcceptanceCriteria.Single();
        var next = new PlannerProposal([new(second.Issue.Id, second.Revision, [new("r1", "One"),]),], [],
            [new(task.Id, task.Current.Revision, [new(second.Issue.Id, second.Revision, "r1", [criterion.Id,]),]),], [], "Reuse");
        var applied = Apply(prior, Prepare([second,]), next, _targets);
        await Assert.That(applied.Tasks.Count).IsEqualTo(1);
        await Assert.That(applied.Tasks[0].Id).IsEqualTo(task.Id);
        await Assert.That(applied.Tasks[0].Revisions.Count).IsEqualTo(2);
        await Assert.That(applied.Tasks[0].Current.Sources.Count).IsEqualTo(2);
        await Assert.That(applied.Tasks[0].Current.AcceptanceCriteria.Single().Id).IsEqualTo(criterion.Id);
    }

    /// <summary>
    /// A proposal cannot introduce a cycle between two new deliveries.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectsDependencyCycleAsync()
    {
        var source = Source(10);
        var first = Delivery("a", source, "r1", "One") with { Prerequisites = [new("b", null, null, "B completed"),], };
        var second = Delivery("b", source, "r2", "Two") with { Prerequisites = [new("a", null, null, "A completed"),], };
        var proposal = Plan([source,], [first, second,]);
        await Assert.That(() => Apply(Empty(), Prepare([source,]), proposal, _targets)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// Partial coverage freezes the entire source inventory and rejects renumbered retries.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task FreezesPartiallyAdmittedRequirementsAsync()
    {
        var source = Source(10);
        var preparation = Prepare([source,]);
        var first = Delivery("a", source, "r1", "One");
        var plan = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "One"), new("r2", "Two"),]),],
            [first,], [], [new(source.Issue.Id, source.Revision, "r2", "Clarify the second outcome."),], "Partial");
        var prior = Apply(Empty(), preparation, plan, _targets);
        await Assert.That(prior.Tasks.Count).IsEqualTo(1);
        await Assert.That(prior.Preparations.Single().Status).IsEqualTo(PreparationStatus.NeedsInput);
        var stored = prior.Inventories.Single().Requirements;
        var retry = new PlannerProposal([new(source.Issue.Id, source.Revision, stored),],
            [Delivery("b", source, stored[1].Id, "Two"),], [], [], "Resolve remaining work");
        var applied = Apply(prior, preparation, retry, _targets);
        await Assert.That(applied.Tasks.Count).IsEqualTo(2);
        await Assert.That(applied.Tasks[0].Id).IsEqualTo(prior.Tasks[0].Id);
        await Assert.That(() => Apply(prior, preparation, plan, _targets)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// Identical delivery intent from a new Issue cannot create a second Task.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectsDuplicateIntentFromDistinctIssueAsync()
    {
        var first = Source(10);
        var second = Source(11);
        var prior = Apply(Empty(), Prepare([first,]), Plan([first,],
            [Delivery("a", first, "r1", "One"),]), _targets);
        var duplicate = Plan([second,], [Delivery("b", second, "r2", "One"),]);
        await Assert.That(() => Apply(prior, Prepare([second,]), duplicate, _targets)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// Cosmetic title, delivery or proof changes cannot create another Task for the same change and result.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectsDuplicateDespiteDifferentProofAsync()
    {
        var first = Source(10);
        var second = Source(11);
        var prior = Apply(Empty(), Prepare([first,]), Plan([first,],
            [Delivery("a", first, "r1", "One"),]), _targets);
        var other = Delivery("b", second, "r2", "One") with
        {
            Title = "Different title",
            Deliverable = "Different delivery wording",
            AcceptanceCriteria = [new("criterion", "One", "Different proof wording"),],
        };
        var duplicate = Plan([second,], [other,]);
        await Assert.That(() => Apply(prior, Prepare([second,]), duplicate, _targets)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// A delivery must describe the intended change and how its acceptance result will be verified.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("scope")]
    [Arguments("objective")]
    [Arguments("proof")]
    public async Task RejectsIncompleteChangeContractAsync(string field)
    {
        var source = Source(10);
        var delivery = Delivery("a", source, "r1", "One");
        delivery = field switch
        {
            "scope" => delivery with { Scope = [], },
            "objective" => delivery with { Objective = "", },
            _ => delivery with { AcceptanceCriteria = [new("criterion", "One", ""),], },
        };
        var proposal = Plan([source,], [delivery,]);
        await Assert.That(() => Apply(Empty(), Prepare([source,]), proposal, _targets)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// An independent delivery is admitted while work depending on an unresolved requirement is retained for clarification.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task PropagatesUnresolvedPrerequisitesAsync()
    {
        var independent = Source(10);
        var missing = Source(11);
        var dependent = Source(12);
        var third = Source(13);
        var dependentDelivery = Delivery("dependent", dependent, "r1", "Dependent") with
        {
            Prerequisites = [new(null, null, null, "Missing result", UnresolvedIssueId: missing.Issue.Id,
                UnresolvedRevision: missing.Revision, UnresolvedRequirementKey: "r1"),],
        };
        var thirdDelivery = Delivery("third", third, "r1", "Third") with
        {
            Prerequisites = [new("dependent", null, null, "Dependent result"),],
        };
        ObservedIssue[] sources = [independent, missing, dependent, third,];
        var proposal = new PlannerProposal(sources.Select(source => new PlannerProposal.Inventory(source.Issue.Id, source.Revision,
                [new("r1", "Requirement"),])).ToArray(),
            [Delivery("independent", independent, "r1", "Independent"), dependentDelivery, thirdDelivery,], [],
            [new(missing.Issue.Id, missing.Revision, "r1", "Clarify this requirement."),], "Independent work stays available.");
        var result = Apply(Empty(), Prepare(sources), proposal, _targets);
        await Assert.That(result.Tasks.Count).IsEqualTo(1);
        await Assert.That(result.Tasks.Single().Current.Title).IsEqualTo("Independent");
        await Assert.That(result.Preparations.Single().Questions.Count).IsEqualTo(3);
    }

    /// <summary>
    /// A requirement cannot be allocated to a Task on a different target branch.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RejectsIncompatibleRequirementTargetAsync()
    {
        var source = Source(10);
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Release work", "release"),]),],
            [Delivery("main", source, "r1", "Release work"),], [], [], "Incompatible target");
        await Assert.That(() => Apply(Empty(), Prepare([source,]), proposal, _targets)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// Equivalent requirements on explicitly distinct branches are independent deliveries even within a single native Issue.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task AllowsIdenticalOutcomeOnDistinctTargetsAsync()
    {
        var source = Source(10);
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision,
                [new("r1", "Outcome", "development"), new("r2", "Outcome", "release"),]),],
            [Delivery("main", source, "r1", "Outcome"), Delivery("release", source, "r2", "Outcome") with { TargetBranch = "release", },],
            [], [], "Same outcome on two targets");
        var targets = new Dictionary<string, string>(_targets) { ["release"] = new('b', 40), };
        var result = Apply(Empty(), Prepare([source,]), proposal, targets);
        await Assert.That(result.Tasks.Count).IsEqualTo(2);
        await Assert.That(result.Tasks.Select(task => task.Current.TargetBranch)).Contains("development");
        await Assert.That(result.Tasks.Select(task => task.Current.TargetBranch)).Contains("release");
        await Assert.That(() => TaskProjectData.Validate(result, result.WorkspaceId, result.Project)).Throws<InvalidDataException>();
    }

    /// <summary>
    /// A Task distinguishes a delivered outcome from behavior explicitly required to remain intact.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task RetainsOutcomeAndFrameCriteriaAsync()
    {
        var source = Source(10);
        var delivery = Delivery("task", source, "outcome", "Change") with
        {
            AcceptanceCriteria = [new("criterion", "Change behavior", "Observe result"),
                new("frame", "Existing API remains compatible", "Run regression", TaskCriterionKind.Frame),],
            Coverage = [new(source.Issue.Id, source.Revision, "outcome", ["criterion",]),
                new(source.Issue.Id, source.Revision, "frame", ["frame",]),],
        };
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision,
                [new("outcome", "Change behavior"), new("frame", "Preserve the existing API", Kind: TaskCriterionKind.Frame),]),],
            [delivery,], [], [], "Outcome and preserved API");
        var result = Apply(Empty(), Prepare([source,]), proposal, _targets);
        await Assert.That(result.Tasks.Single().Current.AcceptanceCriteria.Select(item => item.Kind)).Contains(TaskCriterionKind.Frame);
        await Assert.That(result.Inventories.Single().Requirements.Select(item => item.Kind)).Contains(TaskCriterionKind.Frame);
    }

    /// <summary>
    /// A Frame requirement cannot be mapped to a change outcome, and an Outcome cannot be satisfied by Frame-only evidence.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments(TaskCriterionKind.Frame, TaskCriterionKind.Outcome)]
    [Arguments(TaskCriterionKind.Outcome, TaskCriterionKind.Frame)]
    public async Task RejectsIncompatibleCriterionClassificationAsync(TaskCriterionKind requirementKind, TaskCriterionKind criterionKind)
    {
        var source = Source(10);
        var delivery = Delivery("task", source, "r1", "Result") with
        {
            AcceptanceCriteria = [new("criterion", "Result", "Verification", criterionKind),],
        };
        var proposal = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("r1", "Result", Kind: requirementKind),]),],
            [delivery,], [], [], "Incompatible classification");
        await Assert.That(() => Apply(Empty(), Prepare([source,]), proposal, _targets)).Throws<InvalidDataException>();
    }

    private static TaskProjectData Empty()
    {
        return TaskProjectData.Empty(Guid.NewGuid(), _project);
    }

    private static ObservedIssue Source(long id)
    {
        var issue = new NativeIssue(id, (int)id, $"Issue {id}", "Original Markdown", new Uri($"https://github.com/owner/repo/issues/{id}"),
            "open", null, [], [], null, DateTimeOffset.UnixEpoch);
        return new(issue, IssueIntake.Revision(issue, _project.RepositoryId), true);
    }

    private static (TaskPreparation Request, ObservedIssue[] Sources) Prepare(ObservedIssue[] sources)
    {
        return (new(Guid.NewGuid(), sources.Select(item => item.Reference).ToArray(), "development", false,
            PreparationStatus.Preparing, [], [], [], null, null), sources);
    }

    private static TaskProjectData Apply(TaskProjectData data, (TaskPreparation Request, ObservedIssue[] Sources) input,
        PlannerProposal proposal, IReadOnlyDictionary<string, string> targets)
    {
        return TaskAdmission.Apply(data.WithIssueSnapshots(input.Sources), input.Request, proposal, targets);
    }

    private static PlannerProposal Plan(ObservedIssue[] sources, PlannerProposal.Delivery[] tasks)
    {
        return new(sources.Select(source => new PlannerProposal.Inventory(source.Issue.Id, source.Revision,
                tasks.SelectMany(task => task.Coverage).Where(coverage => coverage.IssueId == source.Issue.Id)
                    .Select(coverage => new SourceRequirement(coverage.RequirementKey, coverage.RequirementKey))
                    .Distinct().ToArray())).ToArray(), tasks, [], [], "Independent outcomes");
    }

    private static PlannerProposal.Delivery Delivery(string key, ObservedIssue source, string requirement, string outcome)
    {
        return new(key, "development", outcome, outcome, "Repository context", [outcome,], ["Use TDD",],
            [new("criterion", outcome, "Test"),], "development", [new(source.Issue.Id, source.Revision, requirement, ["criterion",]),],
            [], "Verified delivery");
    }
}