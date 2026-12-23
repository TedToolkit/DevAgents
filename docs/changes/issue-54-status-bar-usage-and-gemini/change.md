# Improve bottom-right status bar and usage display, and add Gemini runtime support

- Source: [DevAgents Issue #54](https://github.com/TedToolkit/DevAgents/issues/54)
- Baseline: `development`

## Goal

Redesign the Desktop bottom-right status bar to present only AI subscription usage indicators for the three AI providers (**Codex / OpenAI**, **Claude Code / Anthropic**, **Gemini / Google**), and integrate Gemini CLI (`@google/gemini-cli`) as a supported runtime under the provider-neutral `IAgentRuntime` boundary.

## Scope

### Bottom-right status bar & AI usage display
- Display **only** AI usage indicators in the bottom-right status bar, visible both on the welcome view and inside open workspaces.
- Render each of the three AI providers with:
  - Its monochrome vector brand logo on the left (`Codex` / OpenAI, `ClaudeCode` / Anthropic, `Gemini` / Google).
  - A ChatGPT/Codex-style circular usage ring on the right:
    - Single-window quotas render as a full ring.
    - Dual-window quotas with a 5-hour window and a secondary/weekly window render as a horizontally split ring (upper semicircle = 5-hour window, lower semicircle = weekly/secondary window).
- Provide localized hover tooltips and a clickable detail flyout showing per-runtime connection state, quota windows, reset times, observation freshness, sign-in/refresh actions, and a shortcut to Application Settings.

### Multi-runtime & Gemini CLI integration
- Extend `RuntimeKind` with `Gemini = 3`, expose all runtime snapshots via `RuntimeSettingsState.AllRuntimes`, and add `IRuntimeService.SignInAsync(RuntimeKind, IProgress<Uri>, CancellationToken)`.
- Update `RuntimeService` and `AgentWorkflow` to orchestrate multiple `IAgentRuntime` registrations concurrently.
- Implement `GeminiAgentRuntime`, `GeminiInstallation`, `GeminiUsageMapping`, and `GeminiRuntimeOptions` in `DevAgents.Infrastructure` for Google OAuth-backed Gemini CLI discovery, sign-in, model selection, quota mapping (reporting unknown explicitly when unavailable), and headless read-only execution without metered API-key fallback.
- Expose Gemini and default runtime selection in Application Settings (`RuntimeSettingsView`).
