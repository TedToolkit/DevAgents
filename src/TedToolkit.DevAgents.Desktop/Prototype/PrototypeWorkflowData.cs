namespace TedToolkit.DevAgents.Desktop.Prototype;

internal static class PrototypeWorkflowData
{
    public static IReadOnlyList<PrototypeWorkflowStep> ForTask(PrototypeTask task)
    {
        if (task.State == "Failed")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Established the task scope.", task.Description, []),
                new("Implement", "Developer", "Completed", "Prepared a candidate for verification.", task.Changes, [], 1),
                new("Verify", "Verifier", "Failed", "A verification command failed. The candidate is available for investigation.",
                    task.Activity, [new("Blocking", "Verification failed", "Inspect the failed check before authorizing a retry."),], 1),
                new("Review", "Reviewer", "Waiting", "Awaiting successful verification.", "Review has not started.", [], 1),
            ];
        }

        if (task.State == "Canceled")
        {
            if (task.PriorWorkflowSteps.Count > 0)
            {
                return
                [
                    .. task.PriorWorkflowSteps,
                    new("Cancel", "Owner", "Canceled", "The owner stopped further execution.",
                        "The previous stage results remain available for review.", []),
                ];
            }

            return
            [
                new("Plan", "Planner", "Completed", "Established the task scope.", task.Description, []),
                new("Implement", "Developer", "Canceled", "The maintainer stopped the task.", task.Activity, [], 1),
            ];
        }

        if (task.PriorWorkflowSteps.Count > 0)
        {
            return
            [
                .. task.PriorWorkflowSteps,
                new("Verify", "Verifier", "Waiting", "A new verification attempt is requested.",
                    "The previous failed attempt remains visible. Readiness will be reassessed before starting another check.", [], 1),
            ];
        }

        if (task.Agent == "Discovery agent")
        {
            return
            [
                new("Discover", "Discovery agent", "Running", "Inspecting the backlog and repository evidence.",
                    "The discovery run checks existing reports and relevant code for reproducible maintenance opportunities.",
                    [new("Candidate", "Intermittent mesh report", "Reproduction and issue deduplication are needed before publication."),]),
                new("Triage", "Planner", "Waiting", "Prepare findings as repository issues.", "Discovery evidence is required first.", []),
            ];
        }

        if (task.State is "Review" or "Completed")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Established the scope and acceptance criteria.", task.Description, []),
                new("Implement", "Developer", "Completed", "Submitted the first tolerance correction.", task.Changes, [], 1),
                new("Verify", "Verifier", "Completed", "The first candidate passed the focused checks.",
                    "The initial checks passed, with further boundary coverage requested during review.", [], 1),
                new("Review", "Reviewer", "Changes requested", "Found a missing equality-boundary test and requested rework.",
                    "The first candidate requires additional regression coverage before the result is ready.",
                    [new("Blocking", "Equality-boundary coverage missing",
                        "Add a targeted regression case around the tolerance boundary."),], 1),
                new("Implement", "Developer", "Completed", "Addressed the review finding and added the missing regression test.",
                    task.Changes, [], 2),
                new("Verify", "Verifier", "Completed", "Release build and focused regression checks passed on the revised candidate.",
                    "The revised candidate passed the configured build and focused test suite.", [], 2),
                new("Review", "Reviewer", task.State == "Completed" ? "Completed" : "Ready for owner",
                    "Confirmed the blocking finding was resolved on the revised candidate.",
                    "This review is bound to the second candidate. The first review and its findings remain in the workflow history.",
                    [
                        new("Resolved", "Boundary condition lacked coverage",
                            "A targeted regression case was added for the equality boundary."),
                        new("Observation", "Clarify the tolerance explanation",
                            "A short rationale would help future maintenance of the comparison."),
                        new("Passed", "Candidate verification", "No remaining blocking findings were reported by this example review."),
                    ], 2),
            ];
        }

        if (task.State == "Running")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Confirmed the task scope and reproduction criteria.", task.Description, []),
                new("Implement", "Developer", "Running", "Reproducing the failure and inspecting the relevant code.", task.Changes, [], 1),
                new("Verify", "Verifier", "Waiting", "Awaiting a candidate for verification.",
                    "Build and focused tests follow implementation.", [], 1),
                new("Review", "Reviewer", "Waiting", "Awaiting verified changes.", "Review results will appear after verification.", [], 1),
            ];
        }

        var waiting = task.State == "Blocked" ? "Blocked" : "Waiting";
        return
        [
            new("Plan", "Planner", waiting, "Awaiting authorization and prerequisites.", task.Description, []),
            new("Implement", "Developer", "Waiting", "Implementation is queued after planning.",
                "The agent will begin when the task is ready.", []),
            new("Verify", "Verifier", "Waiting", "Awaiting a candidate.", "Verification follows implementation.", []),
            new("Review", "Reviewer", "Waiting", "Awaiting verification.", "Review findings will appear here.", []),
        ];
    }
}