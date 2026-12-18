namespace TedToolkit.DevAgents.Desktop.Prototype;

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
                    "The previous failure remains visible. Readiness will be reassessed before execution.", [], failedStage.Iteration)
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

        if (task.State == "Review")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Confirmed the scope and acceptance criteria.", task.Description, []),
                Red(1, "Reproduced the tolerance regression with a failing assertion."),
                new("Green · Code", "Developer", "Completed", "Implemented the first correction; the regression test passed.",
                    task.Changes, [], 1),
                Refactor(1),
                new("Verify", "Verifier", "Completed", "The first candidate passed focused checks.",
                    "The original tests passed on candidate 1.", [], 1),
                new("Review", "Reviewer", "Changes requested", "Missing equality-boundary test. Return to Red.",
                    "The first candidate requires additional regression coverage.",
                    [new("Blocking", "Equality-boundary coverage missing", "Add a focused test near the tolerance boundary."),], 1),
                Red(2, "Added the boundary test and demonstrated the failure on candidate 1."),
                new("Green · Code", "Developer", "Completed", "Corrected the boundary case; both regression tests pass.",
                    task.Changes, [], 2),
                Refactor(2),
                new("Verify", "Verifier", "Completed", "Release build and focused regression checks passed on candidate 2.",
                    task.Changes, [], 2),
                new("Review", "Reviewer", "Completed", "Confirmed both regressions and resolved the blocking finding.",
                    "This review is bound to candidate 2. Earlier results remain visible.",
                    [new("Resolved", "Boundary coverage", "The targeted equality-boundary test now passes."),
                     new("Passed", "Candidate verification", "No blocking findings remain in the sample review."),], 2),
                new("Deliver", "Delivery Agent", "Ready for owner", "Prepared the reviewed draft delivery.", task.Delivery, [], 2),
            ];
        }

        if (task.State is "Running" or "Failed" or "Completed")
        {
            var running = task.State == "Running";
            var failed = task.State == "Failed";
            var verification = task.State switch
            {
                "Running" => Waiting("Verify", "Verifier", "Verify the exact candidate after implementation.", 1),
                "Failed" => new("Verify", "Verifier", "Failed", "A verification command failed. Inspect the failure before retrying.",
                    task.Activity, [new("Blocking", "Verification failed", "Investigate the failed check before retrying."),], 1),
                _ => new("Verify", "Verifier", "Completed", "Configured checks passed on the candidate.", task.Changes, [], 1),
            };
            return
            [
                new("Plan", "Planner", "Completed", "Confirmed the scope and acceptance criteria.", task.Description, []),
                Red(1, "Acceptance tests reproduced the missing or incorrect behavior."),
                new("Green · Code", "Developer", running ? "Running" : "Completed",
                    running ? "Implementing against the failing tests." : "Implemented the change; the acceptance tests pass.",
                    task.Changes, [], 1),
                running ? Waiting("Refactor", "Developer", "Improve structure while preserving green tests.", 1) : Refactor(1),
                verification,
                running || failed ? Waiting("Review", "Reviewer", "Review requirements, implementation and proof.", 1)
                    : new("Review", "Reviewer", "Completed", "Reviewed the candidate and its evidence.",
                        "The sample result met the review requirements.", [], 1),
                running || failed ? Waiting("Deliver", "Delivery Agent", "Prepare delivery after review.", 1)
                    : new("Deliver", "Delivery Agent", "Completed", "Recorded the accepted repository outcome.", task.Delivery, [], 1),
            ];
        }

        return
        [
            new("Plan", "Planner", task.State == "Blocked" ? "Blocked" : "Waiting", "Awaiting authorization and prerequisites.",
                task.Description, []),
            .. task.RequiresUxDesign
                ? new[] { Waiting("Design", "UX Designer", "Define the interaction, states, accessibility and acceptance criteria."), }
                : [],
            Waiting("Red · Tests", "Test Engineer", "Write acceptance tests and demonstrate the expected baseline failure."),
            Waiting("Green · Code", "Developer", "Make the acceptance tests pass."),
            Waiting("Refactor", "Developer", "Improve structure while preserving behavior when needed."),
            Waiting("Verify", "Verifier", "Run the configured checks on the exact final candidate."),
            Waiting("Review", "Reviewer", "Independently review the candidate and proof."),
            Waiting("Deliver", "Delivery Agent", "Prepare the reviewed delivery."),
        ];
    }

    private static PrototypeWorkflowStep Red(int iteration, string summary)
    {
        return new("Red · Tests", "Test Engineer", "Red proven", summary,
            "The expected assertion failed on the recorded baseline. This qualifies the test as regression evidence.", [], iteration);
    }

    private static PrototypeWorkflowStep Refactor(int iteration)
    {
        return new("Refactor", "Developer", "Skipped", "The small correction needs no additional refactoring.",
            "The green tests and the existing structure support the scoped change.", [], iteration);
    }

    private static PrototypeWorkflowStep Waiting(string stage, string agent, string summary, int iteration = 0)
    {
        return new(stage, agent, "Waiting", summary, "Awaiting the preceding stage and applicable authorization.", [], iteration);
    }
}