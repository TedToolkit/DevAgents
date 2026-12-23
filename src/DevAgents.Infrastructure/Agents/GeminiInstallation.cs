// -----------------------------------------------------------------------
// <copyright file="GeminiInstallation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Agents;

internal static class GeminiInstallation
{
    public static string Resolve(string? executable)
    {
        if (!string.IsNullOrWhiteSpace(executable))
        {
            if (Path.IsPathFullyQualified(executable) && !File.Exists(executable))
            {
                throw new FileNotFoundException("The configured Gemini CLI executable was not found.");
            }

            return executable;
        }

        string[] commandNames = OperatingSystem.IsWindows()
            ? ["gemini.cmd", "gemini.exe", "gemini",]
            : ["gemini",];

        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var name in commandNames)
                {
                    var candidate = Path.Combine(directory.Trim(), name);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        foreach (var candidate in CandidateInstallPaths())
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("Gemini CLI executable was not found.");
    }

    public static string ResolveConfigDirectory(string? overrideDirectory)
    {
        return string.IsNullOrWhiteSpace(overrideDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini")
            : Path.GetFullPath(overrideDirectory);
    }

    private static IEnumerable<string> CandidateInstallPaths()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(appData))
            {
                yield return Path.Combine(appData, "npm", "gemini.cmd");
                yield return Path.Combine(appData, "npm", "gemini.exe");
            }

            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                yield return Path.Combine(localAppData, "npm", "gemini.cmd");
            }

            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                yield return Path.Combine(userProfile, ".npm-global", "bin", "gemini.cmd");
                yield return Path.Combine(userProfile, ".local", "bin", "gemini.cmd");
                yield return Path.Combine(userProfile, "scoop", "shims", "gemini.cmd");
            }

            yield break;
        }

        yield return "/usr/local/bin/gemini";
        yield return "/opt/homebrew/bin/gemini";
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            yield break;
        }

        yield return Path.Combine(userProfile, ".npm-global", "bin", "gemini");
        yield return Path.Combine(userProfile, ".local", "bin", "gemini");
    }
}