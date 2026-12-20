namespace TedToolkit.DevAgents.Infrastructure.Agents;

internal static class PassengerInstallation
{
    public static string? Find()
    {
        var configured = Environment.GetEnvironmentVariable("DEVAGENTS_PASSENGER_EXECUTABLE");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return File.Exists(configured) ? Path.GetFullPath(configured) : null;
        }

        if (OperatingSystem.IsWindows())
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PassengerIDE");
            var candidates = new string[]
            {
                Path.Combine(directory, "current", "Passenger.exe"), Path.Combine(directory, "Passenger.exe"),
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        if (OperatingSystem.IsMacOS())
        {
            const string path = "/Applications/Passenger.app/Contents/MacOS/Passenger";
            return File.Exists(path) ? path : null;
        }

        var localPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "passenger-ide");
        return new[] { localPath, "/usr/local/bin/passenger-ide", "/usr/bin/passenger-ide", }.FirstOrDefault(File.Exists);
    }

    public static string SelectWorkspace(string workingDirectory)
    {
        var solutions = Directory.EnumerateFiles(workingDirectory, "*.slnx").Take(2).ToArray();
        if (solutions.Length == 1)
        {
            return solutions[0];
        }

        if (solutions.Length == 0)
        {
            solutions = Directory.EnumerateFiles(workingDirectory, "*.sln").Take(2).ToArray();
            if (solutions.Length == 1)
            {
                return solutions[0];
            }
        }

        return workingDirectory;
    }
}