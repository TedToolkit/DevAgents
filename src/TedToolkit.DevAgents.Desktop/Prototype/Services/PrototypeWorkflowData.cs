// -----------------------------------------------------------------------
// <copyright file="PrototypeWorkflowData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Services;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal static class PrototypeWorkflowData
{
    public static IReadOnlyList<PrototypeWorkflowStep> ForTask(PrototypeTask task)
    {
        if (task.State == "Canceled")
        {
            return
            [
                .. task.PriorWorkflowSteps,
                new("Cancel", "Owner", "Canceled", "The maintainer stopped further execution.", task.Activity, []),
            ];
        }

        if (task.State == "Paused")
        {
            return
            [
                .. task.PriorWorkflowSteps,
                new("Pause", "Owner", "Paused", "The owner paused the task.", "Resume to reassess the next stage.", []),
            ];
        }

        if (task.PriorWorkflowSteps.Count > 0)
        {
            if (task.State == "Completed")
            {
                return task.PriorWorkflowSteps;
            }

            var next = task.PriorWorkflowSteps.LastOrDefault(step => step.State == "Failed") is { } failedStage
                ? new PrototypeWorkflowStep(failedStage.Stage, failedStage.Agent, "Waiting", "A new attempt is queued.",
                    "Previous failure remains visible. Reassess readiness before execution.",
                    [], failedStage.Iteration, failedStage.Slice)
                : new PrototypeWorkflowStep("Resume", "Coordinator", "Waiting", "The task is queued for continuation.",
                    "The previous stages remain visible. Check current requirements, prerequisites and project policy.", []);
            return [.. task.PriorWorkflowSteps, next,];
        }

        if (task.Agent == "Discovery agent")
        {
            return
            [
                new("Discover", "Discovery agent", "Running", "Inspecting the backlog and repository evidence.",
                    "The discovery run checks existing reports and relevant code for reproducible maintenance opportunities.",
                    [new("Candidate", "Intermittent mesh report", "Reproduction and issue deduplication are needed before publication."),]),
                new("Triage", "Planner", "Waiting", "Prepare findings as repository issue proposals.",
                    "Discovery evidence is required first.", []),
            ];
        }

        if (task.State == "Blocked" && task.Dependency.Contains("External issue", StringComparison.Ordinal))
        {
            return
            [
                new("Plan", "Planner", "Completed", "Investigated the compatibility requirement.", task.Description, []),
                new("Review", "Reviewer", "Changes requested", "The correction belongs to the dependency repository.",
                    "The original change needs a stable diagnostic contract before implementation can continue.",
                    [new("Blocking", "External contract required", "Track the required behavior in the Passenger issue."),]),
                new("Issue proposal", "Issue Author", "Completed", "Prepared a sanitized issue using the destination contribution guide.",
                    "Checked for duplicates and included only a reproducible contract requirement and acceptance criteria.", []),
                new("Issue link", "Coordinator", "Completed", "Linked the authorized native issue.", task.Dependency, []),
                new("Wait", "Coordinator", "Blocked", "Waiting for the external prerequisite.",
                    "The coordinator will reassess the plan after the linked issue delivers the required contract.", []),
            ];
        }

        if (task.IsInvestigation)
        {
            return
            [
                new("Plan", "Planner", "Waiting", "Define the investigation question.", task.Description, []),
                new("Investigate", "Discovery agent", "Waiting", "Collect evidence and reproduce the issue.",
                    "Record the observations and their limitations.", []),
                new("Review", "Reviewer", "Waiting", "Assess the findings and proposed next steps.",
                    "Review the evidence before recommending a change.", []),
                new("Deliver", "Delivery Agent", "Waiting", "Prepare the investigation report.", "Link any proposed follow-up issue.", []),
            ];
        }

        if (task.State is "Review" or "Awaiting merge")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Planned two vertical slices: comparison behavior and equality boundary.",
                    "The whole task acceptance test covers both comparison cases. Each slice has focused regression proof.", []),
                AcceptanceRed(),
                Red(1, "Reproduced the tolerance regression with a failing unit assertion."),
                new("Green · Code", "Developer", "Completed", "Implemented the first correction; the regression test passed.",
                    "The Developer ran the focused tests through the harness and recorded passing candidate-bound evidence. "
                    + task.Changes, [], 1, 1),
                Refactor(1),
                new("Review", "Reviewer", "Changes requested", "Refine slice 2 with an equality-boundary regression test.",
                    "The first candidate requires additional regression coverage.",
                    [new("Blocking", "Equality-boundary coverage missing", "Add a focused test near the tolerance boundary."),], 1, 1),
                new("Plan", "Planner", "Completed", "Updated the next slice with the review finding.",
                    "The task's acceptance criteria and approved scope remain the same.", [], 1, 2),
                Red(2, "Added the boundary test and demonstrated the failure on candidate 1."),
                new("Green · Code", "Developer", "Completed", "Corrected the boundary case; both regression tests pass.",
                    "The Developer ran the current and earlier slice regression checks through the harness; both passed. "
                    + task.Changes, [], 1, 2),
                Refactor(2),
                new("Acceptance · Verify", "Test Engineer", "Completed", "The overall acceptance tests pass on the integrated candidate.",
                    "The Test Engineer ran both planned slices and configured acceptance checks through the harness. "
                    + "The recorded evidence is bound to candidate 2.", []),
                new("Review", "Reviewer", "Completed", "Confirmed both regressions and resolved the blocking finding.",
                    "This review is bound to candidate 2. Earlier results remain visible.",
                    [new("Resolved", "Boundary coverage", "The targeted equality-boundary test now passes."),
                     new("Passed", "Candidate verification", "No blocking findings remain in the sample review."),]),
                new("Deliver", "Delivery Agent", "Completed", "Published the one-commit draft delivery.", task.Delivery, []),
                new("Merge", "Coordinator", "Waiting for merge", "Check the native proposal until integration is observed.",
                    "The worktree is retained while the proposal remains open.", []),
            ];
        }

        if (task.State is "Running" or "Failed" or "Completed")
        {
            var running = task.State == "Running";
            var failed = task.State == "Failed";
            var implementationSummary = task.State switch
            {
                "Running" => "Implementing and running slice checks through the harness.",
                "Failed" => "A required candidate check failed.",
                _ => "Implemented the change and demonstrated passing slice checks.",
            };
            return
            [
                new("Plan", "Planner", "Completed", "Planned one vertical slice with overall acceptance criteria.", task.Description, []),
                AcceptanceRed(),
                Red(1, "The slice unit tests reproduced the missing or incorrect behavior."),
                new("Green · Code", "Developer", task.State, implementationSummary,
                    failed ? task.Activity : task.Changes,
                    failed ? [new("Blocking", "Required check failed", "Investigate the check before retrying implementation."),] : [],
                    1, 1),
                running || failed
                    ? Waiting("Refactor", "Developer", "Improve structure while preserving green tests and recording proof.", 1, 1)
                    : Refactor(1),
                running || failed
                    ? Waiting("Acceptance · Verify", "Test Engineer", "Run overall acceptance tests on the integrated candidate.")
                    : new("Acceptance · Verify", "Test Engineer", "Completed", "Overall acceptance tests passed using harness evidence.",
                        task.Changes, []),
                running || failed ? Waiting("Review", "Reviewer", "Review requirements, implementation and proof.")
                    : new("Review", "Reviewer", "Completed", "Reviewed the candidate and its evidence.",
                        "The sample result met the review requirements.", []),
                running || failed ? Waiting("Deliver", "Delivery Agent", "Prepare delivery after review.")
                    : new("Deliver", "Delivery Agent", "Completed", "Recorded the accepted repository outcome.", task.Delivery, []),
            ];
        }

        return
        [
            new("Plan", "Planner", task.State == "Blocked" ? "Blocked" : "Waiting", "Awaiting authorization and prerequisites.",
                task.Description, []),
            .. task.RequiresUxDesign
                ? new[] { Waiting("Design", "UX Designer", "Define the interaction, states, accessibility and acceptance criteria."), }
                : [],
            Waiting("Acceptance · Red", "Test Engineer", "Write overall acceptance tests and establish baseline proof."),
            Waiting("Unit · Red", "Test Engineer", "Plan the first slice and reproduce its behavioral failure.", 1, 1),
            Waiting("Green · Code", "Developer", "Make the slice tests pass.", 1, 1),
            Waiting("Refactor", "Developer", "Improve structure while preserving behavior when needed.", 1, 1),
            Waiting("Acceptance · Verify", "Test Engineer", "Run overall acceptance tests through the harness."),
            Waiting("Review", "Reviewer", "Independently review the candidate and proof."),
            Waiting("Deliver", "Delivery Agent", "Prepare the reviewed delivery."),
        ];
    }

    private static PrototypeWorkflowStep AcceptanceRed()
    {
        return new("Acceptance · Red", "Test Engineer", "Red proven", "Established the overall observable acceptance tests.",
            "Recorded the expected baseline failure against the full task requirements.", []);
    }

    private static PrototypeWorkflowStep Red(int slice, string summary)
    {
        return new("Unit · Red", "Test Engineer", "Red proven", summary,
            "The expected slice assertion failed on the recorded baseline and qualifies as regression evidence.", [], 1, slice);
    }

    private static PrototypeWorkflowStep Refactor(int slice)
    {
        return new("Refactor", "Developer", "Skipped", "The small correction needs no additional refactoring.",
            "The green tests and the existing structure support the scoped change.", [], 1, slice);
    }

    private static PrototypeWorkflowStep Waiting(string stage, string agent, string summary, int iteration = 0, int slice = 0)
    {
        return new(stage, agent, "Waiting", summary, "Awaiting the preceding stage and applicable authorization.", [], iteration, slice);
    }
}