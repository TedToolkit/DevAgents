# Configure AI Agents and implement the end-to-end Issue-to-Task execution and delivery workflow

- Source: [DevAgents Issue #62](https://github.com/TedToolkit/DevAgents/issues/62)
- Baseline: `development`

## Goal

Introduce configurable AI Agent profiles across Application, Workspace, Group, and Project scopes, activate real AI-driven `Issues + Annotations → Prepare → Tasks` planning in production Desktop, and build out the end-to-end Task execution, verification, review, delivery, and completion workflow.

## Delivery Phases (Initial)

1. **Phase 1 — Agent Configuration & Real Prepare Agent**:
   - Scope-inheritable Agent assignment in Settings (runtime account/provider, model, reasoning effort, starting with the Prepare/Planner role).
   - Real AI `Issues + Annotations → Tasks` preparation matching the active output language, with non-blocking pending/in-progress status visibility and inline AI notes/warnings on results.
2. **Subsequent Phases — Task Execution, Verification, Review & Delivery (B06–B11)**:
   - Recoverable Task dispatch and isolated Git worktrees, writable scoped runtime & Harness (ADR-002), plan-driven TDD stages, single-commit finalization & independent review, and PR/MR or direct-commit delivery with merge observation and cleanup.
