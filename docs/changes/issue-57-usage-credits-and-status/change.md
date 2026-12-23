# Display Credits overage and unavailable states in bottom-right usage indicators

- Source: [DevAgents Issue #57](https://github.com/TedToolkit/DevAgents/issues/57)
- Baseline: `development`

## Goal

Represent **Using Credits (overage)**, **Exhausted (including Credits = 0)**, and **Unavailable** states clearly and consistently across the Desktop bottom-right status bar (`UsageRing`), usage detail flyout (`MainWindow.axaml`), and provider usage telemetry (`Codex` and `Gemini / Antigravity CLI`).

## Scope

### Contracts & runtime telemetry mapping
- Extend `RuntimeUsage` with optional provider-neutral `RuntimeCredits` telemetry (`HasCredits`, `IsUnlimited`, `RemainingBalance`, `OverageEnabled`) and preserve cached `Credits` across stale merges in `RuntimeService`, while keeping `PaidFallbackExcluded` dispatch guardrails strictly unchanged.
- Map Codex `credits`, `spendControlReached`, and `individualLimit` metadata from `account/rateLimits/read` in `CodexUsageMapping`.
- Map Antigravity CLI (`agy`) `useG1Credits` preference and `/credits` JSON balance in `GeminiUsageMapping` and `GeminiAgentRuntime`, leaving Workspace tiers without consumer `/credits` and legacy `@google/gemini-cli` explicitly unknown.

### Bottom-right status bar & usage flyout
- Introduce `UsageIndicatorState` (`Normal`, `UsingCredits`, `Exhausted`, `Unavailable`) as the single source of truth in `RuntimeStatusItem`, `RuntimeUsagePresenter`, and `UsageRing`:
  - **Normal**: standard green/amber/red remaining-quota arc (`100%` logo opacity).
  - **Using Credits**: violet arc on exhausted window(s) with a bottom-right `+` badge (`100%` logo opacity) when remaining Credits `> 0` (or `Unlimited`) and overage is enabled.
  - **Exhausted**: soft-red depleted track with a bottom-right `−` badge (`65%` logo opacity) when included quota is exhausted and Credits are `0`, unavailable, or overage is disabled.
  - **Unavailable**: dashed muted gray ring with an amber `!` badge (`45%` logo opacity) for registered profiles requiring sign-in, failing connection, or missing/unsupported runtimes.
- Update the clickable usage flyout to display status pills (`Using Credits`, `Limit reached`, or connection status) on the account header for single-pool/unavailable runtimes, and per-pool brand icons with independent right-aligned status pills (`Available`, `Using Credits`, or `Limit reached`) on each model pool header for multi-bucket runtimes (evaluating each bucket independently so an exhausted Gemini pool does not mark a healthy Claude/GPT sibling pool as exhausted). Unavailable cards also provide a compact quick-recovery action (`Reconnect` or `Agent settings`), while exhausted (`0% left`) quota rows waiting for reset render as neutral empty gray mini rings, `Credits` footer rows appear only when available Credits (`> 0` or `Unlimited`) are observed (with muted `Overage off` when disabled, and omitted when `0` or unknown), and all new UI strings are localized across all 10 supported languages.
