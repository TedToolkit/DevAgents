## Linked issue

Closes #
<!-- Use `Closes #<number>` when this PR completes the Issue, or `Refs #<number>` for partial work / tracking Issues. -->
<!-- Leave the PR Milestone unset on standard PRs targeting `development` (keep the SemVer Milestone on the linked Issue). Only Release PRs targeting `main` set a PR Milestone. -->

## Summary

-

## Compatibility & risks

<!-- Note any breaking contract changes, `.devagents/` persistence/migration impact, or write `None`. -->

## Verification

- `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` — <!-- e.g. Full passed (N/N tests) or Targeted `-Filter "..."` -->
- `dotnet format whitespace DevAgents.slnx --verify-no-changes` —
- `dotnet format style DevAgents.slnx --verify-no-changes` —
- Not run locally: <!-- e.g. macOS/Linux verification or live subscription turns (or `None`) -->

## Checklist

- [ ] All user-facing text, comments, docs, and commits are in English (Conventional Commits).
- [ ] Any new C# source/test files include the TedToolkit MIT copyright header (`TedToolkit.Build.Sdk`).
- [ ] Layering boundaries respected (`Desktop` -> `Application.Contracts` only; native SDKs stay in `Infrastructure`).
- [ ] Localization files updated if new UI text was added (or N/A).

<!-- Merge policy: use Squash Merge for single-Issue PRs into `development`; use Merge Commit (never Squash) when promoting `development` -> `main` or `milestone/*` -> `development`. -->
