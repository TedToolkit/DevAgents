using JKToolKit.CodexSDK.Infrastructure;

using Microsoft.Extensions.Logging.Abstractions;

namespace TedToolkit.DevAgents.Infrastructure.Agents;

internal static class CodexInstallation
{
    public static string Resolve(string? executable)
    {
        if (!string.IsNullOrWhiteSpace(executable))
        {
            if (Path.IsPathFullyQualified(executable) && !File.Exists(executable))
            {
                throw new FileNotFoundException("The configured Codex executable was not found.");
            }

            return executable;
        }

        var provider = new DefaultCodexPathProvider(new RealFileSystem(), NullLogger<DefaultCodexPathProvider>.Instance);
        try
        {
            return provider.GetCodexExecutablePath(null);
        }
        catch (FileNotFoundException) when (OperatingSystem.IsWindows())
        {
            var packagedExecutable = WindowsCodexInstallation.Find();
            if (packagedExecutable is null)
            {
                throw;
            }

            return packagedExecutable;
        }
    }
}