# Development verification

Use acceptance tests to define the overall observable outcome of behavior changes and bug fixes. For each planned vertical slice, establish relevant failing unit or integration tests, implement the correction, and retain the passing evidence. Keep earlier slice tests green and run the overall acceptance checks on the integrated candidate. Behavior-preserving maintenance uses relevant characterization and regression checks. Review applies to the exact final candidate and its governing requirements.

From the repository root, run the existing solution build and tests:

```powershell
dotnet build TedToolkit.DevAgents.slnx -c Release
dotnet run --project tests/TedToolkit.DevAgents.Tests -c Release --no-build
```

For desktop interaction changes, verify the affected Avalonia views and commands using actual controls. The prototype launches with `--prototype` and uses illustrative data. Open `TedToolkit.DevAgents.slnx` in Passenger for semantic inspection and UI verification.
