# TedToolkit.DevAgents

An autonomous software development and repository management application for individual maintainers and engineering teams. DevAgents coordinates AI agents through reusable TedToolkit Skills, using official Codex subscription authentication and repository-native development tools.

## Getting started

Prerequisites: .NET 11 SDK, Git, the official Codex CLI signed in with a ChatGPT account, and Passenger IDE.

```shell
dotnet restore
dotnet build -c Release
dotnet run --project src/TedToolkit.DevAgents.Desktop
```

The Avalonia desktop window uses SukiUI for a consistent interface and lets you check the Codex connection, inspect a GitHub or GitLab repository, and run a read-only analysis task in a local workspace.

The host uses the `codex` executable on PATH by default. Set `DEVAGENTS_CODEX_EXECUTABLE` to select a different official CLI installation. Use `codex login` for ChatGPT subscription access. Passenger uses its standard platform installation path, or `DEVAGENTS_PASSENGER_EXECUTABLE` when installed elsewhere. DevAgents uses `JKToolKit.CodexSDK` to connect to the installed Codex and configures Passenger MCP for each dispatched workspace.

- [Passenger](https://github.com/Zaneris/passenger)
- [JKToolKit.CodexSDK](https://github.com/JKamsker/JKToolKit.CodexSDK)
- [SukiUI](https://github.com/kikipoulet/SukiUI)

The command-line host also provides the following operations:

```shell
dotnet run --project src/TedToolkit.DevAgents.Desktop -- --check-codex
dotnet run --project src/TedToolkit.DevAgents.Desktop -- --analyze "/absolute/path/to/repository" "Summarize this repository's current architecture."
```

For private repository inspection, provide a credential through a host environment variable and enter its name in the workspace interface. GitLab accepts a custom API base URL, including a self-managed server, port, and path prefix.

## Project guide

- [Product intent](docs/product/README.md)
- [Architecture](docs/architecture/README.md)
- [Development plan](docs/development-plan.md)
- [Contributor guidance](CLAUDE.md)

This initial implementation provides a subscription-connected agent console and read-only repository inspection. The development plan describes automated issue management, isolated implementation, independent review, persisted scheduling, and further integrations.
