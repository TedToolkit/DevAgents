// -----------------------------------------------------------------------
// <copyright file="ProjectStarter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

public static class ProjectStarter
{
    public const string VERIFICATION_PATH = "build/verify.ps1";

    public const string VERIFICATION_SCRIPT = """
        $ErrorActionPreference = 'Stop'
        git fsck --strict
        if ($LASTEXITCODE -ne 0) { throw 'Git integrity check failed.' }
        git show --check --oneline HEAD
        if ($LASTEXITCODE -ne 0) { throw 'Commit whitespace check failed.' }
        $tracked = @(git ls-files)
        if ($LASTEXITCODE -ne 0 -or $tracked -cnotcontains 'README.md') { throw 'Missing README.md.' }
        foreach ($path in $tracked) {
            if ($path.EndsWith('.json')) {
                $null = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
            }
        }
        Write-Host 'Repository verification passed.'
        """ + "\n";
}