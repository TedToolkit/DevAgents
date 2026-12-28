# Implement Reviews for GitHub PRs and GitLab MRs with Issues-parity filtering and UI

- Source: [DevAgents Issue #98](https://github.com/TedToolkit/DevAgents/issues/98)
- Baseline: `development`

## Goal

Bring the **Reviews** tab in DevAgents Desktop to full synchronization, filtering, and visual parity with **Issues**, targeting open **GitHub Pull Requests (PRs)** and **GitLab Merge Requests (MRs)**, with **`reviewer:@me`** as the default filter.

## Scope

### Contracts & Provider Sync (`DevAgents.Application.Contracts`, `DevAgents.Application`, `DevAgents.Infrastructure`)
- Add `NativePullRequest`, `ObservedReview`, and `ReviewObservation` DTOs, plus `Reviews` on `ProjectObservation` and `CachedProjectObservation`, and `DefaultReviewQuery` (`"reviewer:@me "`) on `WorkspaceScopeOverrides`.
- Add `ListPullRequestsAsync` / `StreamOpenPullRequestsAsync` on `IProjectProvider` and implement them in `GitHubProjectProvider` (Octokit) and `GitLabProjectProvider` (NGitLab).
- Synchronize open PRs/MRs in `WorkspaceService.Refresh.cs`, cache them locally via `WorkspaceCacheStore`, and hydrate `AccountAvatars` in the background.
- Support `DefaultReviewQuery` inheritance in `WorkspaceScopeSettingsCoordinator`.

### Query Parser & Local Search (`DevAgents.Desktop`)
- Add `ReviewQuery` and `ReviewSearch` supporting `reviewer:`, `author:`, `assignee:`, `label:`, `milestone:`, `base:`, `head:`, `is:draft` / `is:ready`, `draft:`, `created:`, `updated:`, `project:`, `no:`, `*`, `-` negation, `sort:`, and free-text matching.
- Default Reviews query to `reviewer:@me ` across Project and aggregate scopes, resolving `@me` per owning Project connection.

### Desktop UI, Navigation & Localization (`DevAgents.Desktop`)
- Add `ReviewQueryEditor`, Issues-style `ProjectReviewsView` & `ReviewListRow` presentation, and full-width `ReviewDetailView` with breadcrumb & Back/Forward history support.
- Add `DefaultReviewQuery` setting row in Scope Settings and localize all new strings across all `Localization*.json` files.

## Verification

- Unit, provider/cache/settings, and headless Desktop MVVM tests under `tests/DevAgents.Tests/Reviews/`.
- `dotnet format whitespace --verify-no-changes` and `dotnet format style --verify-no-changes`.
- Full `./build/verify.ps1` verification.
