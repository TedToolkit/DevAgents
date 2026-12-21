using System.Xml.Linq;

using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ArchitectureTests
{
    /// <summary>Verifies the approved compile-time dependency graph and absence of native SDK dependencies outside Infrastructure.</summary>
    [Test]
    [Arguments("Application.Contracts", "")]
    [Arguments("Application", "Application.Contracts")]
    [Arguments("Infrastructure", "Application")]
    [Arguments("Desktop", "Application.Contracts")]
    [Arguments("", "Application,Desktop,Infrastructure")]
    public async Task ProjectReferencesRespectBoundariesAsync(string project, string expected)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "TedToolkit.DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        var name = string.IsNullOrEmpty(project) ? "TedToolkit.DevAgents" : $"TedToolkit.DevAgents.{project}";
        var file = Path.Combine(root.FullName, "src", name, $"{name}.csproj");
        await Assert.That(File.Exists(file)).IsTrue();
        var document = XDocument.Load(file);
        var references = document.Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension((string?)element.Attribute("Include")) ?? "")
            .Select(reference => reference.Replace("TedToolkit.DevAgents.", "", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var expectedReferences = expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal);
        await Assert.That(references.SequenceEqual(expectedReferences)).IsTrue();
        var nativePackage = document.Descendants("PackageReference")
            .Any(element => (string?)element.Attribute("Include") == "JKToolKit.CodexSDK");
        await Assert.That(nativePackage).IsEqualTo(project == "Infrastructure");
    }

    /// <summary>Checks the actual compiled client and core assemblies for native implementation references.</summary>
    [Test]
    public async Task CompiledAssembliesOnlyReferenceAllowedLayersAsync()
    {
        var contracts = typeof(IRuntimeService).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var desktop = typeof(DesktopLauncher).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var application = typeof(RuntimeService).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        await Assert.That(contracts.Any(name => name?.StartsWith("TedToolkit.DevAgents.", StringComparison.Ordinal) == true)).IsFalse();
        await Assert.That(desktop.Where(name => name?.StartsWith("TedToolkit.DevAgents.", StringComparison.Ordinal) == true)
            .SequenceEqual(["TedToolkit.DevAgents.Application.Contracts",])).IsTrue();
        await Assert.That(application.Where(name => name?.StartsWith("TedToolkit.DevAgents.", StringComparison.Ordinal) == true)
            .SequenceEqual(["TedToolkit.DevAgents.Application.Contracts",])).IsTrue();
        foreach (var assembly in contracts.Concat(desktop).Concat(application))
        {
            await Assert.That(assembly?.StartsWith("JKToolKit.CodexSDK", StringComparison.Ordinal) == true
                || assembly is "Octokit" or "NGitLab").IsFalse();
        }
    }
}