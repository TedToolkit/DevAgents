# DevAgents

An autonomous software development and repository management application for individual maintainers and engineering teams. DevAgents coordinates AI agents through reusable TedToolkit Skills, using official Codex subscription authentication and repository-native development tools.

## Getting started

Prerequisites: .NET 11 SDK, Git, the official Codex CLI signed in with a ChatGPT account, and Passenger IDE.

```shell
dotnet restore
dotnet build -c Release
dotnet run --project src/TedToolkit.DevAgents.Desktop
```

The Avalonia desktop window uses SukiUI for a consistent interface and lets you check the Codex connection, inspect a GitHub or GitLab repository, analyze a local workspace, and create a repository issue from a development objective.

The host uses the `codex` executable on PATH by default. Set `DEVAGENTS_CODEX_EXECUTABLE` to select a different official CLI installation. Use `codex login` for ChatGPT subscription access. Passenger uses its standard platform installation path, or `DEVAGENTS_PASSENGER_EXECUTABLE` when installed elsewhere. DevAgents uses `JKToolKit.CodexSDK` to connect to the installed Codex and configures Passenger MCP for each dispatched workspace.

- [Passenger](https://github.com/Zaneris/passenger)
- [JKToolKit.CodexSDK](https://github.com/JKamsker/JKToolKit.CodexSDK)
- [SukiUI](https://github.com/kikipoulet/SukiUI)

The command-line host also provides the following operations:

```shell
dotnet run --project src/TedToolkit.DevAgents.Desktop -- --check-codex
dotnet run --project src/TedToolkit.DevAgents.Desktop -- --analyze "/absolute/path/to/repository" "Summarize this repository's current architecture."
dotnet run --project src/TedToolkit.DevAgents.Desktop -- --create-issue GitHub https://api.github.com/ owner/project DEVAGENTS_GITHUB_TOKEN "/absolute/path/to/repository" "Plan the issue-to-draft delivery workflow."
```

To explore the proposed product experience using illustrative local data and presentation-only interactions:

```shell
dotnet run --project src/TedToolkit.DevAgents.Desktop -- --prototype
```

The prototype includes provider-native namespace and subgroup navigation, many-to-many Issue and Task relationships, dependencies, structured definitions and acceptance criteria, iterative agent workflows, project and task conversations, issue triage within tasks, delivery evidence, discovery, guided repository setup, collaborator reviews, configurable agent roles and scoped engineering rules. DevAgents is written in C#/.NET, and managed repositories may define their own technologies. The prototype is intended for iterative design review.

For private repository inspection, provide a credential through a host environment variable and enter its name in the workspace interface. GitLab accepts a custom API base URL, including a self-managed server, port, and path prefix.

Repository integrations use [Octokit](https://github.com/octokit/octokit.net) for GitHub and [NGitLab](https://github.com/ubisoft/NGitLab) for GitLab.

Issue creation requires a repository credential with issue read/write access. The agent inspects the local workspace and proposes an issue using Codex subscription authentication. DevAgents checks existing issues and publishes or reuses the issue through the selected repository API. Repeating the same objective reuses the issue, including closed issues. The desktop action and `--create-issue` command authorize this repository write.

## Project guide

- [Product intent](docs/product/README.md)
- [Product design](docs/product/design.md)
- [Architecture](docs/architecture/README.md)
- [Development plan](docs/development-plan.md)
- [Contributor guidance](CLAUDE.md)

The development plan describes the path from subscription-connected issue planning to isolated implementation, independent review, persisted scheduling, and further integrations.