// -----------------------------------------------------------------------
// <copyright file="TaskEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed class TaskEditor(TaskDefinition source)
{
    private readonly TaskCriterion[] _criteria = source.AcceptanceCriteria.ToArray();

    private string _title = source.Title;

    private string _objective = source.Objective;

    private string _context = source.Context;

    private string _scope = string.Join("\n", source.Scope);

    private string _constraints = string.Join("\n", source.Constraints);

    private string _deliverable = source.Deliverable;

    private string _branch = source.TargetBranch;

    public int Revision { get; } = source.Revision;

    public void Draw(Widgets ui)
    {
        var size = new Vector2(-135 * ui.Scale, 65 * ui.Scale);
        Gui.InputText("Title", ref _title, 2048);
        Gui.InputText("Target branch", ref _branch, 512);
        Gui.InputTextMultiline("Objective", ref _objective, 32768, size);
        Gui.InputTextMultiline("Context", ref _context, 32768, size);
        Gui.InputTextMultiline("Scope", ref _scope, 32768, size);
        Gui.InputTextMultiline("Constraints", ref _constraints, 32768, size);
        Gui.InputTextMultiline("Deliverable", ref _deliverable, 32768, size);
        ui.Heading("Acceptance criteria", 16);
        for (var i = 0; i < _criteria.Length; i++)
        {
            using var id = ImGuiRaii.ID(i);
            var criterion = _criteria[i];
            var outcome = criterion.Outcome;
            var proof = criterion.Proof;
            Gui.InputTextMultiline("Outcome", ref outcome, 8192, size);
            Gui.InputTextMultiline("Proof", ref proof, 8192, size);
            _criteria[i] = criterion with { Outcome = outcome, Proof = proof, };
        }
    }

    public TaskDefinitionEdit Edit()
    {
        return new(_title, _objective, _context, Lines(_scope), Lines(_constraints), _criteria.ToArray(), _deliverable,
            source.DeliveryMode, TargetBranch: _branch, Kind: source.Kind);
    }

    private static string[] Lines(string value)
    {
        return value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}