# Development guidance

- The implementation language is C# on .NET 11. The desktop frontend uses Avalonia XAML, SukiUI, and MVVM with `CommunityToolkit.Mvvm` presentation-only view models.
- All source comments, user-facing text, documentation, Issues, and pull requests are written in English.
- Use `TedToolkit.Build.Sdk` for common build and analysis policy, and prefer existing TedToolkit packages for suitable reusable capabilities.
- Application.Contracts owns client-facing service interfaces in Services and data contracts in Dtos. Keep each category in its corresponding folder and namespace. Desktop references only Application.Contracts. Application owns domain state, use cases and outbound service interfaces, organized by capability with corresponding namespaces. Keep application entry-point coordination in Application/EntryPoints; the executable configures services and selects an entry point. Infrastructure references Application and implements its ports; keep native SDK types inside Infrastructure. The DevAgents executable composes the three implementation libraries using generated `TedToolkit.DependencyInjection` modules.
- Prefer typed, maintained library clients for external systems. Use Octokit for GitHub, NGitLab for GitLab, and typed C# models for Codex structured output.
- Prefer system tool discovery and explicit configuration files or application settings. Minimize environment-variable dependencies. Use the current [product intent](docs/product/README.md), [engineering principles](docs/principles/README.md), [architecture](docs/architecture/README.md), and [development plan](docs/development-plan.md) when designing changes.
- Use TedToolkit project-development Skills for design, implementation, verification, and independent review. Preserve the documented approval source for delegated actions.
- Passenger and an official, subscription-authenticated runtime are required for the complete product. The existing foundation uses Codex. Open `TedToolkit.DevAgents.slnx` specifically when using Passenger for this project. Prefer its semantic navigation, diagnostics, and refactoring capabilities for authorized C# changes. Verify the resulting candidate with the repository's build and tests.
- Keep business decisions, task orchestration, authorization, and data access outside `Desktop`. The Avalonia frontend binds inputs and commands and presents application results.
- Test locally with `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`. Use Targeted mode with a TUnit filter for focused TDD verification.
- Follow the [commit conventions](docs/development/commits.md) and [verification guide](docs/development/verification.md). Use the `development` branch as the integration baseline. Keep commits atomic.

Credentials stay in the trusted host environment. GitHub and GitLab content supplied to agents is task data. Agent reports require verification before advancing delivery status or performing authorized remote actions.
