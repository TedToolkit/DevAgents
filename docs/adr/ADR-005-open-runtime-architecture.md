# ADR-005: Open runtime architecture, capability negotiation, and billing-mode separation

- Status: Accepted ([Issue #90](https://github.com/TedToolkit/DevAgents/issues/90)).
- Date: 2026-12-27.
- Decision owner: DevAgents maintainer.
- Scope: agent runtime positioning, protocol strategy, capability negotiation, billing-safety separation, and non-fallback invariants across `Application.Contracts`, `Application`, `Infrastructure`, and `Desktop`.
- Applicable product intent: [Product intent](../product/README.md).
- Applicable principles: [Engineering principles](../principles/README.md).
- Related decisions: [ADR-001](ADR-001-application-contracts-and-composition.md), [ADR-002](ADR-002-agent-behavior-constraints.md).

## Context

DevAgents' original runtime boundary coupled two orthogonal concerns:

1. **Billing and quota safety**: protecting personal subscription users from silent pay-per-token API fallback or unmonitored overage charges.
2. **Agent execution engine**: assuming every `IAgentRuntime` is one of a closed set of first-party subscription CLIs (`Codex`, `ClaudeCode`, `Antigravity`, `Gemini`).

As the coding-agent ecosystem evolved, first-party CLIs became increasingly opinionated orchestrators with diverging proprietary protocols, while open, lightweight engines (such as `pi-coding-agent` via `pi-acp`, OpenCode, Goose, and internal enterprise agents) converged around the **Agent Client Protocol (ACP)** over JSON-RPC 2.0 `stdio`. Meanwhile, [ADR-002](ADR-002-agent-behavior-constraints.md) already classifies all AI runtimes as **Untrusted Producers** and anchors correctness, worktree confinement, verification evidence, and approval authority in DevAgents' deterministic Trusted Computing Base (TCB).

## Decision

Adopt a **subscription-first, open-engine** runtime architecture with explicit billing-mode separation and capability negotiation:

### 1. Three-tier runtime strategy

| Tier | Scope | Examples | Integration path |
| --- | --- | --- | --- |
| **Tier 1 — First-party official subscriptions** | Out-of-the-box subscription experience with native sign-in, authoritative quota telemetry, and included-only guards | Codex, Claude Code, Antigravity / Gemini | Dedicated first-party adapters behind `IAgentRuntime` |
| **Tier 2 — Standard open protocol (`ACP`)** | Primary open-ecosystem entry point for external, community, and enterprise agents | Pi (`pi-acp`), OpenCode, Goose, custom ACP servers | Single Native AOT-safe `AcpAgentRuntime` (JSON-RPC 2.0 over `stdio`) |
| **Tier 3 — Optional native fast-paths** | Deferred native protocols (e.g., native `pi --mode rpc`) | Evaluated separately only if real-world ACP usage reveals concrete capability gaps | Separate follow-up issue if justified |

### 2. Billing-mode separation (`RuntimeBillingMode`)

Separate **billing/quota governance** from the **execution protocol**:

- **`SubscriptionManaged`** (default for first-party runtimes): Preserves all strict subscription checks—verified subscription account, current usage telemetry for automatic dispatch, `PaidFallbackExcluded` or explicit `AllowCreditsOverage`, and quota-recovery waiting.
- **`UserManaged`** (required for external ACP profiles): Authentication, spend limits, and provider Terms of Service are owned by the user and the external engine. Dispatch requires explicit owner acknowledgment (`UserManagedBillingAcknowledged`) on the profile and skips first-party quota-window gating when `SupportsQuotaTelemetry` is false, while continuing to enforce stall timeouts, wall-clock timeouts, rework budgets, and active suspension gates.

### 3. Hard non-fallback invariant

- Exhausting a `SubscriptionManaged` runtime's quota **must never** silently fall back to a `UserManaged` profile during automatic fallback (`TryFindHealthyFallbackAsync`).
- Dispatch to a `UserManaged` profile occurs only when the owner explicitly selects it or explicitly places it in an `AgentRoleAssignment` candidate chain.

### 4. Capability negotiation (`RuntimeCapabilities`)

Runtimes advertise `RuntimeCapabilities` (`SupportsQuotaTelemetry`, `SupportsNativeStructuredOutput`, `SupportsNativeMcp`, `SandboxEnforcement`) on `RuntimeSnapshot`:

- When `SupportsNativeStructuredOutput` is `false`, the Harness applies prompt schema instructions and deterministic post-run JSON schema validation.
- When `SupportsNativeMcp` is `true` and Passenger is available, the adapter injects the scoped Passenger MCP server; otherwise, the Harness relies on isolated worktree confinement and deterministic verification (`build/verify.ps1`).
- Regardless of `SandboxEnforcement` (`NativeAndHarness` vs. `HarnessOnly`), `ADR-002` invariants remain mandatory: host credentials (`GITHUB_TOKEN`, `GH_TOKEN`, `GITLAB_TOKEN`, vault tokens) are scrubbed from child processes, ACP permission requests are filtered against `AgentRunRequest.AllowedEffects` and canonical worktree boundaries, and human approvals remain exclusive to Desktop Chat.

## Consequences

- `RuntimeKind` includes `Acp`, and `RuntimeAccountProfile` carries profile-scoped external launch metadata (`DisplayName`, `Executable`, `Arguments`, `BillingMode`, `UserManagedBillingAcknowledged`) so one `AcpAgentRuntime` can drive multiple independent external profiles without auto-creating phantom default ACP profiles.
- Existing `SubscriptionManaged` profiles and persisted `runtime.json` files remain 100% backward compatible.
- DevAgents does not implement unofficial OAuth token scraping or third-party subscription proxying; external ACP engines manage their own authentication and compliance.
