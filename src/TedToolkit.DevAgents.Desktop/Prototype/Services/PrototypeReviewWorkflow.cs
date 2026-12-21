// -----------------------------------------------------------------------
// <copyright file="PrototypeReviewWorkflow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Services;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal static class PrototypeReviewWorkflow
{
    public static IReadOnlyList<PrototypeWorkflowStep> Create(
        PrototypeCodeReview review, (string Runtime, string Model) configuredProfile, string publicationMode)
    {
        var reviewed = review.State is "Review ready" or "Review published";
        var observed = reviewed ? "Completed" : "Waiting";
        var profile = review.Runtime.Length == 0 ? configuredProfile : (review.Runtime, review.Model);
        var publicationState = PublicationState(review.State, publicationMode);

        return
        [
            new("Candidate snapshot", "Coordinator", observed, "Resolve the exact PR/MR revision.",
                $"Source: {review.SourceBranch}\nTarget: {review.TargetBranch}\nCandidate: {review.CandidateRevision}", []),
            new("Candidate checks", "Coordinator", observed, "Collect repository rules, diff and available checks.",
                "Prototype evidence: inspect the candidate in an isolated, read-oriented review context.", []),
            new("Review", "PR/MR Reviewer", reviewed ? "Completed" : "Waiting", review.Verdict, review.Summary,
                review.Findings.ToArray(), AgentId: "A1", Runtime: profile.Runtime, Model: profile.Model),
            new("Review decision", publicationMode == "Automatic" ? "Coordinator" : "Owner", publicationState,
                "Apply the project's review publication policy.",
                $"Publication policy: {publicationMode}. Review approval and merge authority are independent.", []),
            new("Publish review", "Coordinator", review.State == "Review published" ? "Completed" : "Waiting",
                "Publish the candidate-bound report.", "The native review is associated with the observed candidate.", []),
        ];
    }

    private static string PublicationState(string state, string mode)
    {
        if (state == "Review published")
        {
            return "Completed";
        }

        if (state != "Review ready")
        {
            return "Waiting";
        }

        return mode == "Disabled" ? "Blocked" : "Ready for owner";
    }
}