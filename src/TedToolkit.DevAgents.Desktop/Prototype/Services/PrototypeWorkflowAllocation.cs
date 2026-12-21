// -----------------------------------------------------------------------
// <copyright file="PrototypeWorkflowAllocation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.Services;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal static class PrototypeWorkflowAllocation
{
    public static IReadOnlyList<PrototypeWorkflowStep> Assign(
        IReadOnlyList<PrototypeWorkflowStep> steps, string mode, bool independentReviewer,
        Func<string, (string Runtime, string Model)> runtimeForRole)
    {
        var assignments = new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new List<PrototypeWorkflowStep>(steps.Count);
        foreach (var step in steps)
        {
            if (step.Agent is "Owner" or "Coordinator" || step.State == "Skipped")
            {
                result.Add(step with { AgentId = "", Runtime = "", });
                continue;
            }

            var (runtime, model) = runtimeForRole(step.Agent);
            var key = $"{KeyFor(step, mode, independentReviewer, result.Count)}:{runtime}:{model}";
            if (!assignments.TryGetValue(key, out var id))
            {
                id = $"A{assignments.Count + 1}";
                assignments.Add(key, id);
            }

            result.Add(step with { AgentId = id, Runtime = runtime, Model = model, });
        }

        return result;
    }

    private static string KeyFor(PrototypeWorkflowStep step, string mode, bool independentReviewer, int index)
    {
        if ((independentReviewer && step.Agent == "Reviewer") || step.Agent == "Issue Author")
        {
            return $"specialist-{index}";
        }

        return mode switch
        {
            "Per task" => "task",
            "Per TDD slice" when step.Slice > 0 => $"slice-{step.Slice}",
            "Per TDD slice" => step.Agent,
            "Per role" => step.Agent,
            _ => $"stage-{index}",
        };
    }
}