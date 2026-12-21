using System.CodeDom.Compiler;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Avalonia.Controls;

using CommunityToolkit.Mvvm.ComponentModel;

using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents.Tests;

internal sealed partial class ArchitectureTests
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

    /// <summary>Verifies that TedToolkit.DevAgents.Desktop follows the strict MVVM folder and namespace layout.</summary>
    [Test]
    public async Task DesktopProjectFollowsStrictMvvmFolderAndNamespaceLayoutAsync()
    {
        var root = FindRepositoryRoot();
        var desktopRoot = Path.Combine(root, "src", "TedToolkit.DevAgents.Desktop");
        string[] allowedRootFiles =
        [
            "App.axaml",
            "App.axaml.cs",
            "AssemblyInfo.cs",
            "DesktopLauncher.cs",
            "TedToolkit.DevAgents.Desktop.csproj",
        ];
        string[] allowedRootDirectories =
        [
            "Assets",
            "Controls",
            "Localizations",
            "Models",
            "Prototype",
            "Services",
            "Styles",
            "ViewModels",
            "Views",
        ];
        string[] allowedPrototypeDirectories =
        [
            "Controls",
            "Models",
            "Services",
            "Styles",
            "ViewModels",
            "Views",
        ];

        var rootFiles = Directory.GetFiles(desktopRoot)
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var unexpectedRootFiles = rootFiles.Except(allowedRootFiles, StringComparer.Ordinal).ToArray();
        await Assert.That(unexpectedRootFiles).IsEmpty();

        var rootDirectories = Directory.GetDirectories(desktopRoot)
            .Select(Path.GetFileName)
            .Where(name => name is not ("bin" or "obj"))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var unexpectedRootDirectories = rootDirectories.Except(allowedRootDirectories, StringComparer.Ordinal).ToArray();
        await Assert.That(unexpectedRootDirectories).IsEmpty();

        var prototypeRoot = Path.Combine(desktopRoot, "Prototype");
        if (Directory.Exists(prototypeRoot))
        {
            var prototypeRootFiles = Directory.GetFiles(prototypeRoot).Select(Path.GetFileName).ToArray();
            await Assert.That(prototypeRootFiles).IsEmpty();

            var prototypeDirectories = Directory.GetDirectories(prototypeRoot)
                .Select(Path.GetFileName)
                .Order(StringComparer.Ordinal)
                .ToArray();
            var unexpectedPrototypeDirectories = prototypeDirectories
                .Except(allowedPrototypeDirectories, StringComparer.Ordinal)
                .ToArray();
            await Assert.That(unexpectedPrototypeDirectories).IsEmpty();
        }

        var xClassName = XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml");
        foreach (var file in Directory.EnumerateFiles(desktopRoot, "*.*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(desktopRoot, file);
            var segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments[0] is "bin" or "obj")
            {
                continue;
            }

            var directorySegments = segments.Length > 1 ? segments[..^1] : [];
            var expectedNamespace = directorySegments.Length == 0
                ? "TedToolkit.DevAgents.Desktop"
                : $"TedToolkit.DevAgents.Desktop.{string.Join('.', directorySegments)}";

            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                if (segments.SequenceEqual(["AssemblyInfo.cs",]))
                {
                    continue;
                }

                var content = await File.ReadAllTextAsync(file).ConfigureAwait(false);
                var match = NamespaceDeclarationPattern().Match(content);
                await Assert.That(match.Success).IsTrue();
                await Assert.That(match.Groups[1].Value).IsEqualTo(expectedNamespace);
                continue;
            }

            if (file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            {
                if (segments.SequenceEqual(["App.axaml",]))
                {
                    var appDocument = XDocument.Load(file);
                    await Assert.That((string?)appDocument.Root?.Attribute(xClassName)).IsEqualTo("TedToolkit.DevAgents.Desktop.App");
                    continue;
                }

                var document = XDocument.Load(file);
                var rootName = document.Root?.Name.LocalName;
                if (rootName is "Styles" or "ResourceDictionary")
                {
                    var inStylesFolder = directorySegments.SequenceEqual(["Styles",])
                        || directorySegments.SequenceEqual(["Prototype", "Styles",]);
                    await Assert.That(inStylesFolder).IsTrue();
                    continue;
                }

                var inViewOrControlFolder = directorySegments.Length > 0
                    && (directorySegments[0] is "Views" or "Controls"
                        || (directorySegments.Length > 1
                            && directorySegments[0] == "Prototype"
                            && directorySegments[1] is "Views" or "Controls"));
                await Assert.That(inViewOrControlFolder).IsTrue();

                var xClass = (string?)document.Root?.Attribute(xClassName);
                await Assert.That(string.IsNullOrWhiteSpace(xClass)).IsFalse();
                var lastDot = xClass!.LastIndexOf('.', StringComparison.Ordinal);
                var xamlNamespace = lastDot > 0 ? xClass[..lastDot] : "";
                await Assert.That(xamlNamespace).IsEqualTo(expectedNamespace);
            }
        }
    }

    /// <summary>Verifies that hand-authored Desktop types reside in namespaces matching their MVVM role.</summary>
    [Test]
    public async Task DesktopAssemblyTypesMatchMvvmNamespaceConventionsAsync()
    {
        var desktopAssembly = typeof(DesktopLauncher).Assembly;
        string[] approvedNamespaces =
        [
            "TedToolkit.DevAgents.Desktop.Views",
            "TedToolkit.DevAgents.Desktop.ViewModels",
            "TedToolkit.DevAgents.Desktop.Models",
            "TedToolkit.DevAgents.Desktop.Controls",
            "TedToolkit.DevAgents.Desktop.Styles",
            "TedToolkit.DevAgents.Desktop.Services",
            "TedToolkit.DevAgents.Desktop.Prototype.Views",
            "TedToolkit.DevAgents.Desktop.Prototype.ViewModels",
            "TedToolkit.DevAgents.Desktop.Prototype.Models",
            "TedToolkit.DevAgents.Desktop.Prototype.Controls",
            "TedToolkit.DevAgents.Desktop.Prototype.Styles",
            "TedToolkit.DevAgents.Desktop.Prototype.Services",
        ];

        var types = desktopAssembly.GetTypes()
            .Where(type => !type.IsNested
                && type.Namespace?.StartsWith("CompiledAvaloniaXaml", StringComparison.Ordinal) == false
                && !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                && !type.IsDefined(typeof(GeneratedCodeAttribute), inherit: false)
                && type.Name != "Localization"
                && !type.Name.EndsWith("Module", StringComparison.Ordinal))
            .ToArray();

        await Assert.That(types.Length).IsGreaterThan(0);

        foreach (var type in types)
        {
            var ns = type.Namespace!;
            if (type.Name is "App" or "DesktopLauncher")
            {
                await Assert.That(ns).IsEqualTo("TedToolkit.DevAgents.Desktop");
                continue;
            }

            var isApprovedNamespace = approvedNamespaces.Any(prefix =>
                ns.Equals(prefix, StringComparison.Ordinal)
                || ns.StartsWith($"{prefix}.", StringComparison.Ordinal));
            await Assert.That(isApprovedNamespace).IsTrue();

            if (ns.StartsWith("TedToolkit.DevAgents.Desktop.Prototype.", StringComparison.Ordinal))
            {
                await Assert.That(type.IsDefined(typeof(ObsoleteAttribute), inherit: false)).IsTrue();
            }

            if (typeof(Window).IsAssignableFrom(type)
                || type.Name.EndsWith("Window", StringComparison.Ordinal)
                || type.Name.EndsWith("View", StringComparison.Ordinal))
            {
                await Assert.That(IsInMvvmRole(ns, "Views")).IsTrue();
            }
            else if (typeof(Control).IsAssignableFrom(type))
            {
                await Assert.That(IsInMvvmRole(ns, "Views") || IsInMvvmRole(ns, "Controls")).IsTrue();
            }

            if (typeof(ObservableObject).IsAssignableFrom(type)
                || type.Name.EndsWith("ViewModel", StringComparison.Ordinal))
            {
                await Assert.That(IsInMvvmRole(ns, "ViewModels")).IsTrue();
            }
        }
    }

    private static bool IsInMvvmRole(string ns, string role)
    {
        return ns.Equals($"TedToolkit.DevAgents.Desktop.{role}", StringComparison.Ordinal)
            || ns.StartsWith($"TedToolkit.DevAgents.Desktop.{role}.", StringComparison.Ordinal)
            || ns.Equals($"TedToolkit.DevAgents.Desktop.Prototype.{role}", StringComparison.Ordinal)
            || ns.StartsWith($"TedToolkit.DevAgents.Desktop.Prototype.{role}.", StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "TedToolkit.DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        return root.FullName;
    }

    [GeneratedRegex(@"^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*[;{]", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NamespaceDeclarationPattern();
}