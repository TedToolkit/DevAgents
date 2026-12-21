// -----------------------------------------------------------------------
// <copyright file="ProjectStoragePaths.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Workspaces;

public static class ProjectStoragePaths
{
    public const string DIRECTORY_NAME = ".devagents";

    public static string DirectoryFor(string checkout)
    {
        var root = WorkspacePaths.Resolve(checkout, ".");
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException("The project's Git checkout is unavailable.");
        }

        var directory = Path.Combine(root, DIRECTORY_NAME);
        RequireOrdinaryDirectory(directory);
        return directory;
    }

    public static string SubdirectoryFor(string checkout, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Path.GetFileName(name) != name || name is "." or "..")
        {
            throw new ArgumentException("Select a single DevAgents storage directory name.", nameof(name));
        }

        var directory = Path.Combine(DirectoryFor(checkout), name);
        RequireOrdinaryDirectory(directory);
        return directory;
    }

    public static async Task<string> InitializeAsync(string checkout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = DirectoryFor(checkout);
        Directory.CreateDirectory(directory);
        RequireOrdinaryDirectory(directory);
        var ignore = Path.Combine(directory, ".gitignore");
        RequireOrdinaryFile(ignore);
        if (File.Exists(ignore))
        {
            await ValidateIgnoreAsync(ignore, cancellationToken).ConfigureAwait(false);
            return directory;
        }

        var temporary = ignore + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, "*\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, ignore);
        }
        catch (IOException) when (File.Exists(ignore))
        {
            RequireOrdinaryFile(ignore);
            await ValidateIgnoreAsync(ignore, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(temporary);
        }

        return directory;
    }

    private static async Task ValidateIgnoreAsync(string ignore, CancellationToken cancellationToken)
    {
        if ((await File.ReadAllTextAsync(ignore, cancellationToken).ConfigureAwait(false)).Trim() == "*")
        {
            return;
        }

        throw new InvalidDataException("The existing .devagents/.gitignore must ignore all managed content.");
    }

    public static void RequireOrdinaryFile(string path)
    {
        if (new FileInfo(path).LinkTarget is null && !Directory.Exists(path))
        {
            return;
        }

        throw new InvalidDataException("DevAgents project data must use ordinary files.");
    }

    private static void RequireOrdinaryDirectory(string path)
    {
        if (new DirectoryInfo(path).LinkTarget is null && !File.Exists(path))
        {
            return;
        }

        throw new InvalidDataException("DevAgents project storage must use ordinary directories.");
    }
}