# Product intent

Status: approved initial direction in the project planning conversation, 2026-12-18.

TedToolkit.DevAgents serves project maintainers who want a continuously operating, evidence-driven software development team powered by task-executing agents. It supports discovering work, managing repository-native tasks, implementing changes, reviewing and verifying candidates, and advancing approved work with bounded human intervention.

The initial consumers are maintainers of TedToolkit repositories and other trusted repositories using GitHub or a self-managed GitLab instance. They can delegate repository maintenance within their established engineering and authorization policies using their own Codex subscription.

The product provides an Avalonia desktop management interface, durable coordination, repository integration, isolated workspaces, and reusable engineering workflows. Codex provides model inference and subscription authentication. Passenger provides semantic engineering tooling for C# agent workspaces. The initial application requires both installations and is intended to support self-hosted development of DevAgents through measured operational experience.

The product succeeds when it can autonomously identify a verifiable issue, avoid duplication, implement the approved change, independently review the exact candidate, verify its checks, and present a complete review-ready PR or MR on both supported platforms. Human owners control product strategy, major contract changes, and the scope of delegated actions.
