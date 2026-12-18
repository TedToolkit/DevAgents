# DevAgents engineering principles

Status: maintainer-confirmed product and engineering direction, 2026-12-18.

## Deterministic software first

Use ordinary software for operations that have defined inputs, rules and verifiable effects. Repository synchronization, native identity mapping, queue management, dependencies, authorization, Git operations, commit validation, test execution and evidence collection belong to deterministic application services. Reserve AI for engineering judgment, investigation, design, implementation and review where semantic reasoning adds value.

## Govern AI through a harness

Every AI execution has a scoped task and role, explicit inputs, controlled workspace and tool access, bounded time and concurrency, structured expected outputs, and an observable result. The application harness evaluates outputs against the relevant contract, actual Git state and independent tool evidence. A run may request an action. The coordinator determines whether the action is authorized and advances the workflow only when its deterministic conditions are satisfied. Keep evidence and recovery information for failed, interrupted and repeated work.

## Repository-owned engineering context

Git repositories and provider-native issues and pull or merge requests are authoritative engineering artifacts. Use a regular workspace directory with one minimal JSON manifest and independent repository checkouts. Keep engineering guidance in the owning Git repository. Use scoped local files for necessary execution records and task coordination metadata. Keep host secrets and temporary execution artifacts in appropriate local storage. Favor existing repository documentation and ordinary development tools. Derived indexes can be rebuilt from their sources.

## Independent projects and isolated task candidates

One project represents one Git repository. Cross-project collaboration uses provider-native issues and dependencies. Each development task has its own Git worktree and branch. Commit meaningful stage changes separately, retain evidence for each stage, and squash the final verified change into one delivery commit. Complete the task and remove its worktree after integration into the intended target branch is confirmed. Monitor outstanding merge proposals using deterministic provider API polling.

## Observable, test-driven delivery

Use TDD for behavioral changes. Define the overall acceptance proof, then deliver the task in one or more planned vertical slices with applicable unit or integration Red tests, Green implementation and refactoring. Verify the exact integrated candidate against the acceptance criteria and review independently. Preserve the provenance of test and review results across slices and rework. Let the workflow adapt to evidence, record a new plan when warranted, and route independent findings to separate issues. A project or task may choose direct commit or PR/MR delivery, subject to owner authority, provider protection and current evidence. Keep the number of active agents bounded so the application retains capacity for interaction and predictable execution.

## Simple product interactions

Expose task assignment, progress, dependencies, results and actionable decisions in a coherent lifecycle. Keep the desktop presentation thin and use the same application commands and queries for desktop, CLI and MCP. Prefer concise guidance, accessible status indicators and progressive detail.
