// -----------------------------------------------------------------------
// <copyright file="WorkspaceFooter.Runtime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed partial class WorkspaceFooter
{
    private readonly List<(RuntimeSnapshot Account, UsageWindow? Primary, UsageWindow? Secondary)> _rings = [];

    private RuntimeSettingsState? _lastRuntime;

    private DateTimeOffset _lastRefresh;

    private long _expires;

    private int _runtimeChanged;

    private RuntimeSettingsState? _preview;

    /// <summary>Provide in-memory data for the hidden screenshot pass without refreshing accounts.</summary>
    internal void PreviewUsage()
    {
        var state = runtime.State;
        var reset = DateTimeOffset.Now.AddHours(3);
        var sample = state.Snapshot with
        {
            Runtime = RuntimeKind.Codex,
            Connection = RuntimeConnection.Connected,
            AccountName = "alex@example.com",
            Plan = "Pro",
            Usage = state.Snapshot.Usage with { Windows = [new("codex", "codex (primary)", 30, 300, reset),], },
        };
        var gemini = sample with
        {
            Runtime = RuntimeKind.Gemini,
            Plan = "Google AI",
            Usage = sample.Usage with
            {
                Windows =
                [
                    new("Gemini Models", "Weekly Limit Remaining", 66.9, 10080, reset.AddDays(4)),
                    new("Gemini Models", "Five Hour Limit Remaining", 0.6, 300, reset),
                    new("Claude and GPT models", "Weekly Limit Remaining", 100, 10080, reset.AddDays(3)),
                    new("Claude and GPT models", "Five Hour Limit Remaining", 0, 300, reset),
                ],
            },
        };
        _preview = state with { Runtimes = [sample, gemini,], };
        InvalidateRuntime();
        Open("Usage", refresh: false);
    }

    public void InvalidateRuntime()
    {
        Interlocked.Exchange(ref _runtimeChanged, 1);
    }

    private RuntimeSettingsState UpdateRings()
    {
        // The service ages the account snapshots on every read. Reuse them between changes and age ticks.
        if (Interlocked.Exchange(ref _runtimeChanged, 0) == 0 && _lastRuntime is not null && Environment.TickCount64 < _expires)
        {
            return _lastRuntime;
        }

        _expires = Environment.TickCount64 + 15_000;
        var state = _preview ?? runtime.State;
        _lastRuntime = state;
        _rings.Clear();
        foreach (var account in state.AllRuntimes)
        {
            if (account.Connection != RuntimeConnection.Connected)
            {
                if (account.IsRegistered)
                {
                    _rings.Add((account, null, null));
                }

                continue;
            }

            if (account.Usage.Windows.Count == 0)
            {
                _rings.Add((account, null, null));
                continue;
            }

            foreach (var group in account.Usage.Windows.GroupBy(w => w.Bucket, StringComparer.OrdinalIgnoreCase))
            {
                var ordered = group.OrderBy(w => w.DurationMinutes ?? int.MaxValue).ToArray();
                var primary = ordered.FirstOrDefault(w => w.DurationMinutes is >= 240 and <= 360) ?? ordered[0];
                var secondary = ordered.Where(w => !ReferenceEquals(w, primary)).MaxBy(w => w.DurationMinutes ?? -1);
                _rings.Add((account, primary, secondary));
            }
        }

        return state;
    }

    private float RuntimeButtons(float right, float left)
    {
        var scale = ui.Scale;
        var state = UpdateRings();
        var limit = Math.Clamp((int)((((right - left) / scale) - 150) / 26), 1, 8);
        var count = Math.Min(limit, _rings.Count);
        var width = (8 + (26 * Math.Max(1, count))) * scale;
        var x = right - (11 * scale) - width;
        Gui.SetCursorPos(new Vector2(x, 3 * scale));
        var center = Gui.GetCursorScreenPos() + (new Vector2(17, 14.5f) * scale);
        if (ui.StatusButton("Subscription usage", width))
        {
            Open("Usage");
        }

        if (count == 0)
        {
            ui.UsageRing(center, Glyph.Settings, null, null, false, false, false);
        }

        for (var i = 0; i < count; i++)
        {
            var (account, primary, secondary) = _rings[i];
            var symbol = Brand(account.Runtime);
            var priority = state.Preference.Priority;
            var preferred = priority?.Temporary is { } temp
                ? temp.ProfileId == account.ProfileId && temp.Bucket == primary?.Bucket
                : priority?.PreferredProvider == account.Runtime;
            ui.UsageRing(center, symbol, primary?.UsedPercent, secondary?.UsedPercent, secondary is not null,
                account.Connection == RuntimeConnection.Connected, preferred);
            center.X += 26 * scale;
        }

        if (updates?.State is { HasNotice: true, } update)
        {
            var caption = update.Stage == ApplicationUpdateStage.Downloading
                ? $"{update.DownloadProgressPercent}%" : $"Update · {update.Stage}";
            x -= Gui.CalcTextSize(caption).X + (24 * scale);
            Gui.SetCursorPos(new Vector2(x, 3 * scale));
            if (ui.Action(caption))
            {
                preferences.Open(update.ReleasesPageUri);
            }

            if (Gui.IsItemClicked(ImGuiMouseButton.Right))
            {
                ShowSettings = true;
            }
        }

        return x - (8 * scale);
    }

    private void RefreshUsage(bool manual)
    {
        var now = DateTimeOffset.UtcNow;
        if (!manual)
        {
            var state = UpdateRings();
            var interval = state.Preference.EffectiveUsageRefreshIntervalSeconds;
            var minimum = runtimeOptions.UsagePopupMinCooldown.TotalSeconds;
            var maximum = Math.Max(minimum, runtimeOptions.UsagePopupMaxCooldown.TotalSeconds);
            var seconds = (double)interval / Math.Max(1, runtimeOptions.UsagePopupCooldownDivisor);
            var cooldown = TimeSpan.FromSeconds(Math.Clamp(seconds, minimum, maximum));
            var connected = state.AllRuntimes.Where(r => r.Connection == RuntimeConnection.Connected).ToArray();
            if (now - _lastRefresh < cooldown || (connected.Length > 0
                && connected.All(r => r.Usage.ObservedAt is { } observed && now - observed < cooldown)))
            {
                return;
            }
        }

        _lastRefresh = now;
        jobs.Run("Accounts", runtime.RefreshAsync);
    }

    private static Glyph Brand(RuntimeKind kind)
    {
        return kind switch
        {
            RuntimeKind.Codex => Glyph.Knot,
            RuntimeKind.ClaudeCode => Glyph.Burst,
            RuntimeKind.Gemini or RuntimeKind.Antigravity => Glyph.Sparkle,
            _ => Glyph.Project,
        };
    }

    private void Usage()
    {
        var scale = ui.Scale;
        Gui.AlignTextToFramePadding();
        ui.Heading("Subscription usage", 16);
        Gui.SameLine(Gui.GetWindowWidth() - (79 * scale));
        if (ui.IconButton(Glyph.Refresh, "Refresh usage", !jobs.Busy("Accounts"), ui.Muted))
        {
            RefreshUsage(true);
        }

        Gui.SameLine();
        if (ui.IconButton(Glyph.Settings, "Settings", tint: ui.Muted))
        {
            ShowSettings = true;
            Gui.CloseCurrentPopup();
        }

        var state = UpdateRings();
        var index = 0;
        foreach (var account in state.AllRuntimes)
        {
            using var id = ImGuiRaii.ID(index++);
            Gui.Separator();
            Provider(account, state.Preference);
            if (account.Usage.Windows.Count == 0)
            {
                ui.Hint("Usage unavailable");
                continue;
            }

            foreach (var group in account.Usage.Windows.GroupBy(w => w.Bucket, StringComparer.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(group.Key)
                    && !group.Key.Equals(account.Runtime.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    Gui.SetCursorPosY(Gui.GetCursorPosY() + (3 * scale));
                    ui.Heading(group.Key, 13);
                }

                foreach (var window in group.OrderByDescending(w => w.DurationMinutes))
                {
                    Quota(window);
                }
            }
        }
    }

    private void Provider(RuntimeSnapshot account, RuntimePreference preference)
    {
        var scale = ui.Scale;
        var start = Gui.GetCursorScreenPos();
        var left = Gui.GetCursorPosX();
        var width = Gui.GetContentRegionAvail().X;
        var symbol = Brand(account.Runtime);
        var color = symbol switch
        {
            Glyph.Sparkle => Widgets.Color(0x457ae3),
            Glyph.Burst => Widgets.Color(0xd16646),
            _ => _green,
        };
        var connected = account.Connection == RuntimeConnection.Connected;
        var draw = Gui.GetWindowDrawList();
        var background = Gui.GetColorU32(Vector4.Lerp(ui.Panel, color, 0.09f));
        draw.AddRectFilled(start, start + (new Vector2(37) * scale), background, 10 * scale);
        ui.Icon(symbol, start + (new Vector2(8) * scale), color, 21);
        Gui.SetCursorPosX(left + (47 * scale));
        ui.Heading(account.Runtime.ToString(), 15);
        Gui.SameLine();
        using (ImGuiRaii.StyleColor(ImGuiCol.Text, connected ? _green : ui.Muted))
        {
            Gui.TextUnformatted(account.Connection.ToString());
        }

        if (connected)
        {
            Gui.SameLine(left + width - (29 * scale));
            var selected = preference.Priority?.PreferredProvider == account.Runtime;
            var label = selected ? "Clear preference" : "Prefer this provider";
            if (ui.IconButton(selected ? Glyph.StarFilled : Glyph.Star, label, !jobs.Busy("Priority"), selected ? ui.Accent : ui.Muted))
            {
                var next = preference with { Priority = selected ? null : new ProviderPriority(account.Runtime) };
                jobs.Run("Priority", ct => runtime.SetPreferenceAsync(next, ct));
            }
        }
        else if (account.ProfileId is { } profile && profile != Guid.Empty
            && account.Connection is RuntimeConnection.SignInRequired or RuntimeConnection.Failed)
        {
            Gui.SameLine();
            if (ui.Action("Reconnect", !jobs.Busy("Reconnect")))
            {
                var progress = new Progress<Uri>(preferences.Open);
                jobs.Run("Reconnect", ct => runtime.ReconnectProfileAsync(profile, progress, ct));
            }
        }

        var subtitle = _refresh || _preview is not null ? $"{account.AccountName}   {account.Plan}".Trim() : "";
        if (subtitle.Length > 0)
        {
            var end = start + new Vector2(width - (35 * scale), 40 * scale);
            draw.PushClipRect(start, end, true);
            draw.AddText(start + (new Vector2(47, 21) * scale), Gui.GetColorU32(ui.Muted), subtitle);
            draw.PopClipRect();
            if (Gui.IsMouseHoveringRect(start, end))
            {
                Gui.SetTooltip(subtitle);
            }
        }

        Gui.Dummy(new Vector2(0, 10 * scale));
    }

    private void Quota(UsageWindow window)
    {
        var scale = ui.Scale;
        var start = Gui.GetCursorScreenPos();
        var width = Gui.GetContentRegionAvail().X;
        var remaining = window.UsedPercent is { } value && double.IsFinite(value) ? Math.Clamp(100 - value, 0, 100) : double.NaN;
        var color = remaining switch
        {
            double.NaN => ui.Muted,
            < 10 => _danger,
            < 25 => _warning,
            _ => _green,
        };
        var duration = window.DurationMinutes switch
        {
            10080 => "Weekly",
            300 => "5 hours",
            _ => window.Name.Replace(" Limit Remaining", "", StringComparison.OrdinalIgnoreCase),
        };
        var text = double.IsNaN(remaining) ? "Unknown" : $"{remaining:0.#}% remaining";
        var right = start.X + width;
        var result = right - Gui.CalcTextSize(text).X;
        var draw = Gui.GetWindowDrawList();
        draw.AddText(new Vector2(result, start.Y), Gui.GetColorU32(color), text);
        draw.PushClipRect(start, new Vector2(result - (6 * scale), start.Y + (18 * scale)), true);
        draw.AddText(start, Gui.GetColorU32(ImGuiCol.Text), duration);
        if (window.ResetsAt is { } reset)
        {
            var offset = Math.Max(65 * scale, Gui.CalcTextSize(duration).X + (10 * scale));
            draw.AddText(start + new Vector2(offset, 0), Gui.GetColorU32(ui.Muted), $"Resets {reset.LocalDateTime:MMM d, HH:mm}");
        }

        draw.PopClipRect();
        var bar = start + new Vector2(0, 20 * scale);
        var track = Gui.GetColorU32(Vector4.Lerp(ui.Panel, ui.Muted, 0.14f));
        draw.AddRectFilled(bar, bar + new Vector2(width, 5 * scale), track, 3 * scale);
        if (remaining > 0)
        {
            var length = width * (float)(remaining / 100);
            draw.AddRectFilled(bar, bar + new Vector2(length, 5 * scale), Gui.GetColorU32(color), 3 * scale);
        }

        Gui.Dummy(new Vector2(width, 33 * scale));
        if (!Gui.IsItemHovered())
        {
            return;
        }

        Gui.SetTooltip($"{window.Bucket} · {window.Name}\n{text}   {window.ResetsAt?.LocalDateTime:g}");
    }
}