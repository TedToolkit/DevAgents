// -----------------------------------------------------------------------
// <copyright file="ProjectSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class ProjectSettings(Widgets ui, IWorkspaceService workspace, WorkspaceModel model, UiJobs jobs,
    IRuntimeService runtime)
{
    private readonly Dictionary<ProjectContextCategory, string> _patterns = [];

    private WorkspaceSettingsScope? _current;

    private WorkspaceScopeOverrides? _draft;

    private string _issueQuery = "";

    private string _reviewQuery = "";

    private string _script = "";

    private string _prompt = "";

    private Guid _setupId;

    private int _generation;

    public void Draw(ProjectData? project, Location route)
    {
        if (route.Tab == ChatTabKind.Setup && project is not null)
        {
            Setup(project);
            return;
        }

        var scope = new WorkspaceSettingsScope(model.Root, route.Group?.Provider, route.Group?.Server,
            route.Group?.GroupPath, project?.Registration.ProjectStateId, project?.Identity);
        if (_current != scope)
        {
            _current = scope;
            _draft = null;
            jobs.Run($"Settings {++_generation}", async ct =>
            {
                var data = await workspace.ReadScopeSettingsAsync(scope, ct).ConfigureAwait(true);
                if (_current != scope)
                {
                    return;
                }

                _draft = data.Overrides;
                _issueQuery = _draft.DefaultIssueQuery ?? "";
                _reviewQuery = _draft.DefaultReviewQuery ?? "";
            });
        }

        if (_draft is null)
        {
            ui.Hint("Loading settings...");
            return;
        }

        ui.Setting("Issue refresh interval (seconds)", "Use 0 to inherit the sync interval.", () =>
        {
            var interval = _draft.IssueSyncIntervalSeconds ?? 0;
            if (!Gui.InputInt("##interval", ref interval, 0, 0))
            {
                return;
            }

            _draft = _draft with { IssueSyncIntervalSeconds = interval > 0 ? interval : null, };
        });
        ui.Setting("Default issue filter", "Leave blank to inherit the parent query.",
            () => Gui.InputTextWithHint("##issues", "Inherit", ref _issueQuery, 4096));
        ui.Setting("Default review filter", "Leave blank to inherit the parent query.",
            () => Gui.InputTextWithHint("##reviews", "Inherit", ref _reviewQuery, 4096));
        ui.Setting("Default delivery mode", "How completed tasks integrate changes.", () =>
            ui.Choice("##delivery", _draft.DefaultDeliveryMode?.ToString() ?? "Inherit",
                Enum.GetNames<TaskDeliveryMode>().Prepend("Inherit"),
                v => _draft = _draft with { DefaultDeliveryMode = Enum.TryParse<TaskDeliveryMode>(v, out var mode) ? mode : null, }));
        ui.Setting("Require approval before delivery", "Wait for a decision before publishing.", () =>
            ui.Choice("##approval", _draft.RequireDeliveryApproval?.ToString() ?? "Inherit", ["Inherit", "True", "False",],
                v => _draft = _draft with { RequireDeliveryApproval = bool.TryParse(v, out var value) ? value : null, }));
        ui.Setting("Output language", "Language used for generated content.", () =>
            ui.Choice("##output", _draft.OutputLanguage?.ToString() ?? "Inherit",
                Enum.GetNames<AppearanceLanguage>().Prepend("Inherit"),
                v => _draft = _draft with { OutputLanguage = Enum.TryParse<AppearanceLanguage>(v, out var lang) ? lang : null, }));
        if (Gui.CollapsingHeader("Agent assignments"))
        {
            Assignments();
        }

        if (ui.Action("Save", !jobs.Busy("Save settings"), true))
        {
            var changed = _draft with
            {
                DefaultIssueQuery = string.IsNullOrWhiteSpace(_issueQuery) ? null : _issueQuery,
                DefaultReviewQuery = string.IsNullOrWhiteSpace(_reviewQuery) ? null : _reviewQuery,
            };
            jobs.Run("Save settings", async ct =>
            {
                await workspace.UpdateScopeSettingsAsync(scope, changed, ct).ConfigureAwait(true);
                _current = null;
                model.Reload();
            });
        }

        if (project is not null)
        {
            Gui.Separator();
            ui.Hint(project.Registration.CheckoutPath);
            if (ui.Action("Remove project"))
            {
                jobs.Confirm($"Remove {project.Name} from this workspace?", () =>
                    jobs.Run("Remove", ct => workspace.RemoveAsync(project.Identity, ct)));
            }
        }
    }

    private void Assignments()
    {
        foreach (var role in Enum.GetValues<AgentRole>())
        {
            using var id = ImGuiRaii.ID((int)role);
            var assignments = _draft!.AgentAssignments ?? [];
            var assigned = assignments.FirstOrDefault(a => a.Role == role);
            var caption = assigned is null ? "Inherit" : $"{assigned.Runtime}   {assigned.ModelId}";
            using var combo = ImGuiRaii.Combo(role.ToString(), caption);
            if (!combo)
            {
                continue;
            }

            var others = assignments.Where(a => a.Role != role).ToList();
            if (Gui.Selectable("Inherit", assigned is null))
            {
                _draft = _draft with { AgentAssignments = others.Count == 0 ? null : others, };
                continue;
            }

            foreach (var profile in runtime.State.AllRuntimes)
            {
                using var profileId = ImGuiRaii.ID($"{profile.Runtime}-{profile.ProfileId}");
                ui.Hint($"{profile.Runtime}   {profile.AccountName}");
                foreach (var option in profile.Models)
                {
                    if (Gui.Selectable(option.DisplayName + "##" + option.Id))
                    {
                        var update = new AgentRoleAssignment(role, profile.ProfileId, profile.Runtime, option.Id,
                            option.DefaultReasoningEffort, assigned?.Fallbacks);
                        _draft = _draft with { AgentAssignments = [.. others, update,], };
                    }
                }
            }
        }
    }

    private string[] Paths(ProjectContextCategory category)
    {
        return _patterns[category].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    private void Setup(ProjectData project)
    {
        var setup = project.Project.Setup;
        if (setup is null)
        {
            ui.Hint("Refresh the project to load its setup.");
            if (ui.Action("Refresh project"))
            {
                jobs.Run("Refresh", ct => workspace.RefreshAsync(project.Identity, ct));
            }

            return;
        }

        if (_setupId != project.Registration.ProjectStateId)
        {
            _setupId = project.Registration.ProjectStateId;
            foreach (var category in Enum.GetValues<ProjectContextCategory>())
            {
                _patterns[category] = string.Join("\n", setup.Configuration.PatternsFor(category));
            }

            _script = setup.Configuration.VerificationScript ?? "";
            _prompt = setup.Configuration.VerificationPrompt ?? "";
        }

        ui.Section("Verification", $"Project checks for {setup.Branch}");
        Gui.InputText("Script path", ref _script, 2048);
        Gui.InputTextMultiline("Instructions", ref _prompt, 32768, new Vector2(-115 * ui.Scale, 100 * ui.Scale));
        if (Gui.CollapsingHeader("Context files"))
        {
            ui.Hint("Enter one path pattern per line.");
            foreach (var category in Enum.GetValues<ProjectContextCategory>())
            {
                var value = _patterns[category];
                Gui.InputTextMultiline(category.ToString(), ref value, 8192, new Vector2(-130 * ui.Scale, 68 * ui.Scale));
                _patterns[category] = value;
            }
        }

        if (ui.Action("Save setup", !jobs.Busy("Setup"), true))
        {
            var config = setup.Configuration with
            {
                Architecture = Paths(ProjectContextCategory.Architecture),
                Testing = Paths(ProjectContextCategory.Testing),
                Product = Paths(ProjectContextCategory.Product),
                Delivery = Paths(ProjectContextCategory.Delivery),
                Principles = Paths(ProjectContextCategory.Principles),
                Issues = Paths(ProjectContextCategory.Issues),
                Other = Paths(ProjectContextCategory.Other),
                VerificationScript = string.IsNullOrWhiteSpace(_script) ? null : _script,
                VerificationPrompt = string.IsNullOrWhiteSpace(_prompt) ? null : _prompt,
            };
            jobs.Confirm($"Save verification settings for {project.Name} on {setup.Branch}?", () =>
                jobs.Run("Setup", ct => workspace.SaveProjectSetupAsync(project.Identity, config, ct, setup.Branch)));
        }

        ui.Heading("Project context");
        ui.Markdown("map", setup.ContextMapPreview);
    }
}