// -----------------------------------------------------------------------
// <copyright file="Preferences.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class Preferences(Widgets ui, IAppearanceService appearance, IRuntimeService runtime,
    INotificationService notifications, IWorkspaceService workspace, IDiagnosticsService diagnostics,
    WorkspaceModel model, UiJobs jobs, IApplicationUpdateService? updates = null)
{
    private string _token = "";

    private string _server = "";

    private string _note = "";

    private string? _status;

    private RepositoryPlatform _provider;

    private DiagnosticFeedbackCategory _category;

    public void Draw()
    {
        var preference = appearance.State.Preference;
        ui.Heading("Appearance");
        ui.Choice("Theme", preference.Theme, Enum.GetValues<AppearanceTheme>(), value =>
            jobs.Run("Theme", ct => appearance.SetPreferenceAsync(preference with { Theme = value, }, ct)));
        ui.Choice("Palette", preference.Palette, Enum.GetValues<AppearancePalette>().Where(p => p != AppearancePalette.Custom), value =>
            jobs.Run("Palette", ct => appearance.SetPreferenceAsync(preference with { Palette = value, }, ct)));
        Gui.Separator();
        Runtime();
        Gui.Separator();
        Connections();
        Gui.Separator();
        ui.Heading("Notifications");
        var settings = notifications.State.Settings;
        var enabled = settings.Enabled;
        if (ui.Check("Enable notifications", ref enabled))
        {
            jobs.Run("Notifications", ct =>
                notifications.UpdateSettingsAsync(settings with { Enabled = enabled, }, cancellationToken: ct));
        }

        ui.Choice("Privacy", settings.PrivacyLevel, Enum.GetValues<NotificationPrivacyLevel>(), level =>
            jobs.Run("Privacy", ct => notifications.UpdateSettingsAsync(settings with { PrivacyLevel = level, }, cancellationToken: ct)));
        ui.Hint(notifications.State.Error);
        Gui.Separator();
        ui.Heading("Diagnostics");
        ui.Choice("Category", _category, Enum.GetValues<DiagnosticFeedbackCategory>(), v => _category = v);
        Gui.InputTextMultiline("Note", ref _note, 8192, new Vector2(-100 * ui.Scale, 68 * ui.Scale));
        if (ui.Action("Capture snapshot"))
        {
            var project = model.Selected;
            var request = new DiagnosticSnapshotRequest(new(model.Root, model.Title, project?.Name,
                project?.Registration.CheckoutPath, project?.Registration.ProjectStateId, "ImGui"), _category, _note);
            jobs.Run("Diagnostics", async ct =>
                _status = (await diagnostics.CaptureSnapshotAsync(request, ct).ConfigureAwait(true)).BundleDirectory);
        }

        ui.Wrap(_status);
        ui.Hint(diagnostics.LogsDirectory);
        if (updates is not null)
        {
            Gui.Separator();
            ui.Heading($"Updates   ·   {updates.State.CurrentVersion}");
            ui.Hint(updates.State.StatusMessage);
            if (ui.Action("Check for updates"))
            {
                jobs.Run("Updates", ct => updates.CheckForUpdatesAsync(true, ct));
            }
        }
    }

    private void Runtime()
    {
        var state = runtime.State;
        var pref = state.Preference;
        ui.Heading("Agent runtimes");
        foreach (var snapshot in state.AllRuntimes)
        {
            using var id = ImGuiRaii.ID($"{snapshot.Runtime}-{snapshot.ProfileId}");
            if (ui.Action($"{snapshot.Runtime}   {snapshot.AccountName}   {snapshot.Connection}", true,
                pref.Runtime == snapshot.Runtime && pref.SelectedProfileId == snapshot.ProfileId))
            {
                Set(pref with
                {
                    Runtime = snapshot.Runtime,
                    SelectedProfileId = snapshot.ProfileId,
                    ModelId = null,
                    ReasoningEffort = null,
                });
            }

            ui.Hint(snapshot.Diagnostic);
        }

        if (ui.Action("Refresh accounts", !jobs.Busy("Accounts")))
        {
            jobs.Run("Accounts", runtime.RefreshAsync);
        }

        Gui.SameLine();
        if (ui.Action("Sign in", !jobs.Busy("Sign in")))
        {
            jobs.Run("Sign in", ct => runtime.SignInAsync(new Progress<Uri>(Open), ct));
        }

        ui.Choice("Model", pref.ModelId ?? "Default", state.Snapshot.Models.Select(m => m.Id).Prepend("Default"),
            id => Set(pref with { ModelId = id == "Default" ? null : id, ReasoningEffort = null, }));
        var selected = state.Snapshot.Models.FirstOrDefault(m => pref.ModelId is null ? m.IsDefault : pref.ModelId == m.Id);
        if (selected is not null)
        {
            ui.Choice("Reasoning", pref.ReasoningEffort ?? "Default", selected.ReasoningEfforts.Prepend("Default"),
                value => Set(pref with { ReasoningEffort = value == "Default" ? null : value, }));
        }

        var limit = pref.EffectiveMaxConcurrentAgents;
        if (Gui.SliderInt("Concurrent agents", ref limit, 1, 32))
        {
            Set(pref with { MaxConcurrentAgents = limit, });
        }

        ui.Hint(state.DispatchDiagnostic);

        void Set(RuntimePreference value)
        {
            jobs.Run("Runtime", ct => runtime.SetPreferenceAsync(value, ct));
        }
    }

    private void Connections()
    {
        ui.Heading("Connections");
        foreach (var connection in workspace.State.Connections)
        {
            using var id = ImGuiRaii.ID(connection.Connection.Id.ToString());
            ui.Wrap($"{connection.DisplayName}   {connection.ServerLabel}   {connection.AccountHandle}");
            Gui.SameLine();
            if (Gui.SmallButton("Remove"))
            {
                jobs.Confirm($"Remove {connection.DisplayName}?", () => jobs.Run("Remove connection",
                    ct => workspace.RemoveConnectionAsync(connection.Connection.Id, ct)));
            }
        }

        ui.Choice("Provider", _provider, Enum.GetValues<RepositoryPlatform>(), item => _provider = item);
        Gui.InputTextWithHint("Server", "Optional server address", ref _server, 2048);
        Gui.InputText("Token", ref _token, 4096, ImGuiInputTextFlags.Password);
        if (ui.Action("Connect", _token.Length > 0 && !jobs.Busy("Connect")))
        {
            var credential = _token;
            _token = "";
            jobs.Run("Connect", ct => workspace.ConnectAsync(credential, false, null, ct, provider: _provider,
                serverAddress: string.IsNullOrWhiteSpace(_server) ? null : _server));
        }

        Gui.SameLine();
        if (ui.Action("Discover repositories", model.Root is not null))
        {
            jobs.Run("Discover", workspace.DiscoverAsync);
        }

        foreach (var checkout in workspace.State.DiscoveredCheckouts)
        {
            ui.Wrap(checkout.RelativePath);
            foreach (var remote in checkout.Remotes)
            {
                foreach (var account in workspace.State.Connections.Where(c => workspace.IsCompatibleConnection(remote, c.Connection)))
                {
                    using var id = ImGuiRaii.ID($"{checkout.RelativePath}-{remote.Name}-{account.Connection.Id}");
                    if (ui.Action($"Link {remote.Name} as {account.DisplayName}"))
                    {
                        var root = model.Root!;
                        var selection = new WorkspaceRemoteSelection(root, checkout.RelativePath, remote.Name, remote.FullName);
                        jobs.Confirm($"Register {checkout.RelativePath} as {account.DisplayName}?", () =>
                            jobs.Run("Register", ct => workspace.RegisterAsync(Path.GetFullPath(checkout.RelativePath, root),
                                remote.Name, account.Connection.Id, false, ct, selection)));
                    }
                }
            }
        }
    }

    public void Open(Uri uri)
    {
        if (!(uri.Scheme is "https" || (uri.Scheme == "http" && uri.IsLoopback)))
        {
            return;
        }

        jobs.Run("Browser", _ =>
        {
            using var process = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true, });
            return Task.CompletedTask;
        });
    }
}