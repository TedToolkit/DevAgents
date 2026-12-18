# Commit conventions

Use English commit messages with a concise Conventional Commits subject. Choose a type that reflects the change, such as `feat`, `fix`, `refactor`, `test`, `docs` or `chore`. Add an optional scope when it clarifies ownership. Use the body for material rationale and evidence references when needed.

Examples:

```text
test: reproduce the reported issue
fix: correct repository issue synchronization
refactor: simplify task dispatch
docs: clarify the workspace layout
```

For DevAgents-managed development tasks, checkpoint commits record meaningful changes from test design, implementation, refactoring and later corrections. Delivery combines the reviewed changes into one commit. The final message describes the user-visible change and follows the owning repository's commit guide. The coordinator retains the checkpoint identities and evidence in its execution records.
