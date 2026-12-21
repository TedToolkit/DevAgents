// -----------------------------------------------------------------------
// <copyright file="PrototypeTaskDefinition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeTaskDefinition(
    string Kind, string Objective, string Scope, string Constraints, IReadOnlyList<string> AcceptanceCriteria,
    string ExpectedDelivery, string SourceRevision)
{
    public bool IsCompleteFor(string sourceRevision)
    {
        return SourceRevision == sourceRevision && !string.IsNullOrWhiteSpace(Kind) && !string.IsNullOrWhiteSpace(Objective)
               && !string.IsNullOrWhiteSpace(Scope) && !string.IsNullOrWhiteSpace(Constraints)
               && !string.IsNullOrWhiteSpace(ExpectedDelivery)
               && AcceptanceCriteria.Count > 0 && AcceptanceCriteria.All(criterion => !string.IsNullOrWhiteSpace(criterion));
    }

    public static PrototypeTaskDefinition ForSample(string objective, string sourceRevision)
    {
        return new("Development", objective, "Limit the change to the behavior requested by the linked issue requirements.",
            "Follow the repository principles and architecture. Preserve existing supported behavior and use TDD.",
            ["Confirm the expected behavior.", "Verify the result with relevant evidence.",],
            "A reviewed change with candidate-bound verification and one delivery commit.", sourceRevision);
    }
}