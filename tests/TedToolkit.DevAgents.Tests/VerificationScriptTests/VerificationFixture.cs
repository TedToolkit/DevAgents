// -----------------------------------------------------------------------
// <copyright file="VerificationFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text.Json;

namespace TedToolkit.DevAgents.Tests.VerificationScriptTests;

internal sealed class VerificationFixture : IDisposable
{
    private const string FAKE_DOTNET = """
        $ErrorActionPreference = 'Stop'
        $arguments = @($args)
        $record = @{ arguments = $arguments; directory = (Get-Location).Path } | ConvertTo-Json -Compress
        [IO.File]::AppendAllText($env:DEVAGENTS_TEST_COMMAND_LOG, $record + [Environment]::NewLine)
        $step = $arguments[0]
        Write-Output "Native fixture: $step"
        if ($step -eq 'restore' -and $env:DEVAGENTS_TEST_DELAY -eq 'true') {
            Start-Sleep -Milliseconds 350
        }
        if ($step -eq 'run') {
            $directory = $arguments[[Array]::IndexOf($arguments, '--results-directory') + 1]
            $report = Join-Path $directory 'tests.trx'
            $counters = 'total="1" executed="1" passed="1" failed="0" error="0" timeout="0" aborted="0"'
            $xml = '<TestRun><ResultSummary><Counters ' + $counters + ' /></ResultSummary></TestRun>'
            switch ($env:DEVAGENTS_TEST_REPORT) {
                'zero' {
                    $xml = '<TestRun><ResultSummary><Counters total="0" executed="0" passed="0" failed="0" error="0" timeout="0" aborted="0" /></ResultSummary></TestRun>'
                }
                'failed' {
                    $xml = '<TestRun><ResultSummary><Counters total="1" executed="1" passed="0" failed="1" error="0" timeout="0" aborted="0" /></ResultSummary></TestRun>'
                }
                'contradictory-counters' {
                    $xml = '<TestRun><ResultSummary><Counters total="1" executed="1" passed="2" failed="0" error="0" timeout="0" aborted="0" /></ResultSummary></TestRun>'
                }
                'contradictory-result' {
                    $xml = '<TestRun><Results><UnitTestResult outcome="Failed" /></Results><ResultSummary><Counters ' + $counters + ' /></ResultSummary></TestRun>'
                }
                'malformed' { $xml = '<TestRun>' }
                'wrong-root' { $xml = '<Other><ResultSummary><Counters ' + $counters + ' /></ResultSummary></Other>' }
                'missing-counters' { $xml = '<TestRun><ResultSummary /></TestRun>' }
                'summary-blocked' { [void][IO.Directory]::CreateDirectory((Join-Path $directory 'verification.json')) }
            }
            if ($env:DEVAGENTS_TEST_REPORT -ne 'missing') {
                [IO.File]::WriteAllText($report, $xml)
            }
        }
        if ($step -eq $env:DEVAGENTS_TEST_FAIL_STEP) {
            exit ([int]$env:DEVAGENTS_TEST_FAIL_CODE)
        }
        exit 0
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"devagents verification {Guid.NewGuid():N}");

    private readonly string _pwsh = FindPowerShell();

    public VerificationFixture()
    {
        Directory.CreateDirectory(_root);
        try
        {
            Directory.CreateDirectory(Path.Combine(Repository, "build"));
            Directory.CreateDirectory(Path.Combine(Repository, "tests", "TedToolkit.DevAgents.Tests"));
            Directory.CreateDirectory(OutsideDirectory);
            Directory.CreateDirectory(ToolsDirectory);
            Directory.CreateDirectory(EmptyToolsDirectory);

            var source = FindScript();
            File.Copy(source, ScriptPath);
            File.WriteAllText(Path.Combine(Repository, "TedToolkit.DevAgents.slnx"), $"<Solution><!-- {_root} --></Solution>");
            File.WriteAllText(Path.Combine(Repository, "global.json"), "{}");
            File.WriteAllText(Path.Combine(Repository, "tests", "TedToolkit.DevAgents.Tests", "TedToolkit.DevAgents.Tests.csproj"),
                "<Project />");
            File.WriteAllText(FakeScriptPath, FAKE_DOTNET);
            CreateDotnetShim();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string Repository
    {
        get
        {
            return Path.Combine(_root, "repository with spaces");
        }
    }

    public string OutputDirectory
    {
        get
        {
            return Path.Combine(_root, "run output");
        }
    }

    public string OutsideDirectory
    {
        get
        {
            return Path.Combine(_root, "outside");
        }
    }

    private string ToolsDirectory
    {
        get
        {
            return Path.Combine(_root, "tools");
        }
    }

    private string EmptyToolsDirectory
    {
        get
        {
            return Path.Combine(_root, "empty tools");
        }
    }

    private string ScriptPath
    {
        get
        {
            return Path.Combine(Repository, "build", "verify.ps1");
        }
    }

    private string FakeScriptPath
    {
        get
        {
            return Path.Combine(ToolsDirectory, "fake-dotnet.ps1");
        }
    }

    private string LogPath
    {
        get
        {
            return Path.Combine(_root, "commands.jsonl");
        }
    }

    public async Task<InvocationResult> InvokeAsync(
        IReadOnlyList<string> args, string failureStep = "", int failureCode = 17, string report = "valid",
        bool noDotnet = false, bool delay = false)
    {
        var start = new ProcessStartInfo(_pwsh)
        {
            WorkingDirectory = OutsideDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new string[] { "-NoProfile", "-NonInteractive", "-File", ScriptPath, }.Concat(args))
        {
            start.ArgumentList.Add(argument);
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        start.Environment["PATH"] = noDotnet ? EmptyToolsDirectory : ToolsDirectory + Path.PathSeparator + path;
        start.Environment["DEVAGENTS_TEST_PWSH"] = _pwsh;
        start.Environment["DEVAGENTS_TEST_DOTNET_SCRIPT"] = FakeScriptPath;
        start.Environment["DEVAGENTS_TEST_COMMAND_LOG"] = LogPath;
        start.Environment["DEVAGENTS_TEST_FAIL_STEP"] = failureStep;
        start.Environment["DEVAGENTS_TEST_FAIL_CODE"] = failureCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["DEVAGENTS_TEST_REPORT"] = report;
        start.Environment["DEVAGENTS_TEST_DELAY"] = delay ? "true" : "false";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start PowerShell.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return new(process.ExitCode, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    public bool IsRepositoryDirectory(string directory)
    {
        var solution = Path.Combine(directory, "TedToolkit.DevAgents.slnx");
        var expected = Path.Combine(Repository, "TedToolkit.DevAgents.slnx");
        return File.Exists(solution) && File.ReadAllText(solution) == File.ReadAllText(expected);
    }

    public Invocation[] ReadInvocations()
    {
        if (!File.Exists(LogPath))
        {
            return Array.Empty<Invocation>();
        }

        return File.ReadAllLines(LogPath).Select(line =>
        {
            using var document = JsonDocument.Parse(line);
            var value = document.RootElement;
            var args = value.GetProperty("arguments").EnumerateArray().Select(item => item.GetString()!).ToArray();
            return new Invocation(value.GetProperty("directory").GetString()!, args);
        }).ToArray();
    }

    public static JsonDocument ReadSummary(string directory)
    {
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "verification.json")));
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        Directory.Delete(_root, true);
    }

    private void CreateDotnetShim()
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(ToolsDirectory, "dotnet.cmd"), """
                @echo off
                "%DEVAGENTS_TEST_PWSH%" -NoProfile -NonInteractive -File "%DEVAGENTS_TEST_DOTNET_SCRIPT%" %*
                exit /b %ERRORLEVEL%
                """);
            return;
        }

        var shim = Path.Combine(ToolsDirectory, "dotnet");
        File.WriteAllText(shim, """
            #!/bin/sh
            exec "$DEVAGENTS_TEST_PWSH" -NoProfile -NonInteractive -File "$DEVAGENTS_TEST_DOTNET_SCRIPT" "$@"
            """);
        File.SetUnixFileMode(shim, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static string FindPowerShell()
    {
        var name = OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh";
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        foreach (var path in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            var candidate = Path.Combine(path.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("PowerShell 7 is required for verification contract tests.");
    }

    private static string FindScript()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (DirectoryInfo? current = directory; current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "TedToolkit.DevAgents.slnx")))
            {
                return Path.Combine(current.FullName, "build", "verify.ps1");
            }
        }

        throw new DirectoryNotFoundException("The DevAgents repository could not be located.");
    }

    internal sealed record InvocationResult(int ExitCode, string Output, string Errors);

    internal sealed record Invocation(string Directory, IReadOnlyList<string> Arguments);
}