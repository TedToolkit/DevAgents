# ADR-003 — Application-owned repository Connections

- Status: Accepted direction; implementation tracked by [Issue #30](https://github.com/TedToolkit/DevAgents/issues/30).
- Approval: the maintainer confirmed application-wide Connections with per-Project selection and requested implementation on 2026-12-21.
- Scope: repository-provider registration, authorization and local persistence.

## Context

Workspace manifests currently contain provider Connection definitions and Projects refer to them by ID. A maintainer using multiple Workspaces repeats account configuration. Credential rotation, removal and account selection are tied to the active Workspace even when several Projects use the same provider account and token. Portable Workspace files can also be copied to another installation where the referenced host credentials differ or are unavailable.

The [engineering principles](../principles/README.md) keep machine-specific configuration in application settings, engineering configuration in its owning repository, and credentials in secure host storage. The application must retain the native repository identity, independent Project authority and the existing Workspace portability model.

## Decision

Application Settings owns an installation-local versioned catalog of repository Connections. Each Connection identifies one stable logical ID, provider, canonical API endpoint and verified native account. Multiple Connections for the same provider account and endpoint may use distinct credentials and scopes. The account list defaults each Connection to its verified provider display name or username. The application caches optional nickname and avatar metadata and retains existing custom names.

Each project's portable `.devagents/project.json` retains its chosen Connection ID and expected native account ID alongside its provider-native repository identity ([#35](https://github.com/TedToolkit/DevAgents/issues/35) supersedes the Workspace manifest). Each Project resolves its binding against the application catalog. Provider, endpoint and expected account must match. Establishing or changing the binding requires verified access to the exact repository. A missing or conflicting binding leaves the registration available for explicit repair.

The catalog retains non-secret credential references. Each explicit authorization or reconnection uses a distinct host credential reference and authority generation. Publish the new reference after verification and durable credential storage or explicit session-only setup. A renewable OAuth authorization stores its access token, refresh token and expiration together. Automatic rotation preserves its credential reference and verified account. Coordinate rotation under the catalog claim and wait briefly for competing writers, and fence provider read results by the access token used for the request. Credential removal persists the logical Connection's removal before retiring the secret. The catalog durably records retired credential references to prevent them from becoming active again or being assigned to a different Connection. The catalog must never import a removed or conflicting ID from a copied legacy manifest. A legacy secret can be reused only with independent host-side provider and endpoint provenance and verification of its native account; otherwise the maintainer explicitly reconnects.

All linked Projects observe current catalog authority and fence asynchronous results, caches and Task admission against it. Changes to one Project's binding do not change other Projects' bindings. Provider adapters consume only the verified and compatible authority resolved by Application.

## Considered approaches

| Approach | Consequence |
| --- | --- |
| Keep Connection definitions in each Workspace | Preserves the version 1 format; requires duplicate account configuration and allows copied manifests to carry authority metadata independently of the host. |
| Configure a global provider default | Supports one account per provider conveniently; cannot express distinct accounts, endpoints or token scopes for independent Projects. |
| Installation-local catalog with explicit Project bindings | Reuses accounts across Workspaces and supports deliberate per-Project authorization. Requires versioned migration and explicit repair when an installation lacks the binding. |

## Consequences

The catalog must persist and coordinate credential lifecycle independently of Workspace windows. Repositories and their managed directories can move between installations without moving secrets. A copied project resolves only to matching local authority or displays a reconnect/rebind path. Migration must preserve existing Project identities and avoid ambiguity or credential disclosure. The architecture does not require synchronization of application catalogs or secrets across installations.
