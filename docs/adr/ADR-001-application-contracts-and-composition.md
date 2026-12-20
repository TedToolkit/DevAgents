# ADR-001: Separate application contracts and composition

- Status: Accepted direction, implementation pending.
- Date: 2026-12-20.
- Decision owner: DevAgents maintainer. The maintainer directed the contract-only Desktop dependency and separate composition executable, and clarified that Domain responsibilities should remain in Application with Infrastructure depending on Application.
- Scope: production project dependencies and the ownership of public and external service contracts.
- Applicable product intent: [Product intent](../product/README.md).
- Applicable principles: [Engineering principles](../principles/README.md).
- Supersedes: the three-project dependency layout in the initial architecture proposal.

## Decision

Use five production projects. Application.Contracts publishes application-service interfaces and their input/output values for interaction surfaces. Desktop references Application.Contracts only. Application implements those services and owns business state, decisions, orchestration, and outbound service interfaces. Infrastructure references Application and implements the outbound interfaces. The DevAgents executable is the composition root and references the three implementation projects to assemble a single process.

```mermaid
flowchart TD
    Root["DevAgents (executable)"] --> Desktop
    Root --> Application
    Root --> Infrastructure
    Desktop --> Contracts["Application.Contracts"]
    Application --> Contracts
    Infrastructure --> Application
```

Reuse shared frontend-facing value types from Application.Contracts inside Application and its adapters when their semantics match. Keep internal domain and outbound-only values in Application. Native SDK, credential, process, Git and persistence implementation types remain in Infrastructure. No Domain, Domain.Shared or Infrastructure.Contracts project is introduced.

## Context and trade-offs

| Option | Evidence and decisive trade-off | Outcome |
| --- | --- | --- |
| Keep the initial three-project layout | Desktop and Application currently access Codex-native types; the executable also supplies the composition root. Architectural conventions alone allow presentation code to access the implementation assemblies. | Replaced |
| Full DDD project partition with separate Domain and shared/outbound contracts | ABP describes separate application-service contracts and domain-owned repository abstractions. The current DevAgents domain and use cases evolve together; additional domain or outbound-contract projects would introduce more boundaries and potential duplicate value types. | Deferred |
| Separate the frontend contract and executable, keep Application as the core | The frontend can compile using only application-service contracts. The core owns external service abstractions and is independently testable with substitute adapters. The executable can use the existing generated dependency injection without exposing concrete adapters to the Desktop assembly. | Selected |

The decision prioritizes compile-time dependency boundaries, reuse of existing value models, a single executable, and deterministic application services. The extra contract and executable projects are justified by enforcing presentation isolation while keeping the core cohesive.

## Consequences and review triggers

- Application.Contracts has no DevAgents project dependencies and contains only client-facing contracts and associated values. Application depends on it and remains independent of the runtime, UI and persistence frameworks used by other layers.
- Infrastructure remains replaceable behind Application-owned ports. Desktop depends only on the frontend contract and its presentation dependencies. The executable owns composition, host configuration and process entry points. The UI library owns window and view lifecycle through its presentation entry points. Dependency registration remains based on the existing TedToolkit tooling.
- Public model, status, event and result values can be used by a future MCP or CLI client without referencing native SDKs. Separate adapter diagnostics and transport types stay in Infrastructure.
- Review this decision if domain rules require independently reusable ownership, independent deployment becomes a product requirement, or a new module exposes a real boundary that the current five projects cannot enforce.

## Sources

- [ABP layered solution structure](https://abp.io/docs/latest/solution-templates/layered-web-application/solution-structure).
- [Microsoft .NET architecture guide: Clean Architecture](https://learn.microsoft.com/en-us/dotnet/standard/modern-web-apps-azure-architecture/common-web-application-architectures).
- [Current DevAgents architecture](../architecture/README.md).
