// -----------------------------------------------------------------------
// <copyright file="ArchitectureTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.CodeDom.Compiler;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Avalonia.Controls;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Runtimes;
using DevAgents.Desktop;

namespace DevAgents.Tests;

internal sealed partial class ArchitectureTests
{
    private static readonly string[] _mvvmRoles =
    [
        "Controls",
        "Models",
        "Services",
        "Styles",
        "ViewModels",
        "Views",
    ];

    /// <summary>Verifies the approved compile-time dependency graph and absence of native SDK dependencies outside Infrastructure.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("Application.Contracts", "")]
    [Arguments("Agents", "Application.Contracts")]
    [Arguments("Application", "Agents,Application.Contracts")]
    [Arguments("Infrastructure", "Application")]
    [Arguments("Desktop", "Application.Contracts")]
    [Arguments("", "Application,Desktop,Infrastructure")]
    public async Task ProjectReferencesRespectBoundariesAsync(string project, string expected)
    {
        var root = FindRepositoryRoot();
        var name = string.IsNullOrEmpty(project) ? "DevAgents" : $"DevAgents.{project}";
        var file = Path.Combine(root, "src", name, $"{name}.csproj");
        await Assert.That(File.Exists(file)).IsTrue();
        var document = XDocument.Load(file);
        var references = document.Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension((string?)element.Attribute("Include")) ?? "")
            .Select(reference => reference.Replace("DevAgents.", "", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var expectedReferences = expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal);
        await Assert.That(references.SequenceEqual(expectedReferences)).IsTrue();
        var nativePackage = document.Descendants("PackageReference")
            .Any(element => (string?)element.Attribute("Include") == "JKToolKit.CodexSDK");
        await Assert.That(nativePackage).IsEqualTo(project == "Infrastructure");
    }

    /// <summary>Verifies the single-window principle: MainWindow is the only OS Window subclass in Desktop.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DesktopAssemblyHasOnlyMainWindowAsOsWindowAsync()
    {
        var windowTypes = typeof(App).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(Window).IsAssignableFrom(type))
            .Select(type => type.Name)
            .ToArray();
        await Assert.That(windowTypes.Length).IsEqualTo(1);
        await Assert.That(windowTypes[0]).IsEqualTo("MainWindow");
    }

    /// <summary>Checks the actual compiled client and core assemblies for native implementation references.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task CompiledAssembliesOnlyReferenceAllowedLayersAsync()
    {
        var contracts = typeof(IRuntimeService).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var agents = typeof(DevAgents.Agents.OutputLanguageResolver)
            .Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var desktop = typeof(DesktopLauncher).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var application = typeof(RuntimeService).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        await Assert.That(contracts.Any(name => name?.StartsWith("DevAgents.", StringComparison.Ordinal) == true)).IsFalse();
        await Assert.That(agents.Where(name => name?.StartsWith("DevAgents.", StringComparison.Ordinal) == true)
            .SequenceEqual(["DevAgents.Application.Contracts",])).IsTrue();
        await Assert.That(desktop.Where(name => name?.StartsWith("DevAgents.", StringComparison.Ordinal) == true)
            .SequenceEqual(["DevAgents.Application.Contracts",])).IsTrue();
        await Assert.That(application.Where(name => name?.StartsWith("DevAgents.", StringComparison.Ordinal) == true)
            .OrderBy(name => name, StringComparer.Ordinal)
            .SequenceEqual(["DevAgents.Agents", "DevAgents.Application.Contracts",])).IsTrue();
        foreach (var assembly in contracts.Concat(agents).Concat(desktop).Concat(application))
        {
            await Assert.That(assembly?.StartsWith("JKToolKit.CodexSDK", StringComparison.Ordinal) == true
                || assembly is "Octokit" or "NGitLab").IsFalse();
        }
    }

    /// <summary>Verifies that DevAgents.Desktop follows the strict MVVM folder and namespace layout.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DesktopProjectFollowsStrictMvvmFolderAndNamespaceLayoutAsync()
    {
        var root = FindRepositoryRoot();
        var desktopRoot = Path.Combine(root, "src", "DevAgents.Desktop");
        string[] allowedRootFiles =
        [
            "App.axaml",
            "App.axaml.cs",
            "AssemblyInfo.cs",
            "DesktopLauncher.cs",
            "DevAgents.Desktop.csproj",
        ];
        string[] allowedRootDirectories =
        [
            .. _mvvmRoles,
            "Assets",
            "Localizations",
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
                ? "DevAgents.Desktop"
                : $"DevAgents.Desktop.{string.Join('.', directorySegments)}";
            var roleNamespace = directorySegments.Length == 0
                ? "DevAgents.Desktop"
                : $"DevAgents.Desktop.{directorySegments[0]}";

            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                if (segments.SequenceEqual(["AssemblyInfo.cs",]))
                {
                    continue;
                }

                var content = await File.ReadAllTextAsync(file).ConfigureAwait(false);
                var match = NamespaceDeclarationPattern().Match(content);
                await Assert.That(match.Success).IsTrue();
                var actualNamespace = match.Groups[1].Value;
                await Assert.That(actualNamespace == expectedNamespace || actualNamespace == roleNamespace).IsTrue();
                continue;
            }

            if (file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            {
                if (segments.SequenceEqual(["App.axaml",]))
                {
                    var appDocument = XDocument.Load(file);
                    await Assert.That((string?)appDocument.Root?.Attribute(xClassName)).IsEqualTo("DevAgents.Desktop.App");
                    continue;
                }

                var document = XDocument.Load(file);
                var rootName = document.Root?.Name.LocalName;
                var roleFolder = directorySegments.FirstOrDefault();
                if (rootName is "Styles" or "ResourceDictionary")
                {
                    await Assert.That(roleFolder).IsEqualTo("Styles");
                    continue;
                }

                await Assert.That(roleFolder is "Views" or "Controls").IsTrue();

                var xClass = (string?)document.Root?.Attribute(xClassName);
                await Assert.That(string.IsNullOrWhiteSpace(xClass)).IsFalse();
                var lastDot = xClass!.LastIndexOf('.', StringComparison.Ordinal);
                var xamlNamespace = lastDot > 0 ? xClass[..lastDot] : "";
                await Assert.That(xamlNamespace == expectedNamespace || xamlNamespace == roleNamespace).IsTrue();
            }
        }
    }

    /// <summary>Verifies that hand-authored Desktop types reside in namespaces matching their MVVM role.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DesktopAssemblyTypesMatchMvvmNamespaceConventionsAsync()
    {
        var desktopAssembly = typeof(DesktopLauncher).Assembly;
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
                await Assert.That(ns).IsEqualTo("DevAgents.Desktop");
                continue;
            }

            var isApprovedNamespace = _mvvmRoles.Any(role => IsInMvvmRole(ns, role));
            await Assert.That(isApprovedNamespace).IsTrue();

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

    /// <summary>Verifies Desktop MVVM folder references, XAML xmlns hygiene, and DynamicResource localization keys.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DesktopFrontendReferencesRespectMvvmAndXamlBoundariesAsync()
    {
        var root = FindRepositoryRoot();
        var desktopRoot = Path.Combine(root, "src", "DevAgents.Desktop");
        var modelsDir = Path.Combine(desktopRoot, "Models");
        foreach (var file in Directory.EnumerateFiles(modelsDir, "*.cs", SearchOption.AllDirectories))
        {
            var content = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            await Assert.That(content.Contains("DevAgents.Desktop.ViewModels", StringComparison.Ordinal)).IsFalse();
            await Assert.That(content.Contains("DevAgents.Desktop.Views", StringComparison.Ordinal)).IsFalse();
            await Assert.That(content.Contains("DevAgents.Desktop.Controls", StringComparison.Ordinal)).IsFalse();
        }

        var viewModelsDir = Path.Combine(desktopRoot, "ViewModels");
        foreach (var file in Directory.EnumerateFiles(viewModelsDir, "*.cs", SearchOption.AllDirectories))
        {
            var content = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            await Assert.That(content.Contains("DevAgents.Desktop.Views", StringComparison.Ordinal)).IsFalse();
            await Assert.That(content.Contains("DevAgents.Desktop.Controls", StringComparison.Ordinal)).IsFalse();
        }

        var locResourcesFile = Directory.EnumerateFiles(
            Path.Combine(desktopRoot, "Services"),
            "DesktopLocalizationResources.cs",
            SearchOption.AllDirectories).Single();
        var locResourcesContent = await File.ReadAllTextAsync(locResourcesFile).ConfigureAwait(false);
        var definedLocKeys = LocalizationDictionaryKeyPattern()
            .Matches(locResourcesContent)
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(desktopRoot, "*.axaml", SearchOption.AllDirectories))
        {
            var content = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            foreach (Match match in XmlnsPrefixPattern().Matches(content))
            {
                var prefix = match.Groups[1].Value;
                if (prefix == "x")
                {
                    continue;
                }

                var usagePattern = FormattableString.Invariant($@"(?<!xmlns:)\b{Regex.Escape(prefix)}[:|]");
                await Assert.That(Regex.IsMatch(content, usagePattern, RegexOptions.CultureInvariant)).IsTrue();
            }

            foreach (Match match in DynamicLocResourcePattern().Matches(content))
            {
                await Assert.That(definedLocKeys.Contains(match.Groups[1].Value)).IsTrue();
            }
        }
    }

    /// <summary>Verifies that global App styles enable ToolTip.ShowOnDisabled and disable-able buttons define a disabled reason.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DisabledButtonsDefineDisabledTooltipReasonAsync()
    {
        var root = FindRepositoryRoot();
        var desktopRoot = Path.Combine(root, "src", "DevAgents.Desktop");
        var appXaml = await File.ReadAllTextAsync(Path.Combine(desktopRoot, "App.axaml")).ConfigureAwait(false);
        await Assert.That(appXaml.Contains(":is(Button), :is(SplitButton)", StringComparison.Ordinal)).IsTrue();
        await Assert.That(appXaml.Contains("ToolTip.ShowOnDisabled", StringComparison.Ordinal)).IsTrue();

        string[] buttonTags = ["Button", "ToggleButton", "SplitButton", "ChoiceSplitButton",];
        foreach (var folder in new[] { "Views", "Controls", })
        {
            var dir = Path.Combine(desktopRoot, folder);
            foreach (var file in Directory.EnumerateFiles(dir, "*.axaml", SearchOption.AllDirectories))
            {
                var document = XDocument.Load(file);
                foreach (var element in document.Descendants()
                    .Where(node => buttonTags.Contains(node.Name.LocalName, StringComparer.Ordinal)))
                {
                    var hasDirectIsEnabled = element.Attributes().Any(attr => attr.Name.LocalName == "IsEnabled");
                    var hasContainerIsEnabled = element.Ancestors()
                        .TakeWhile(ancestor => ancestor.Name.LocalName is not ("WorkspaceFlyout" or "MenuFlyout" or "Button.Flyout"
                            or "TabItem" or "DataTemplate"))
                        .Any(ancestor => ancestor.Attributes().Any(attr => attr.Name.LocalName == "IsEnabled"));
                    if (!hasDirectIsEnabled && !hasContainerIsEnabled)
                    {
                        continue;
                    }

                    var hasDisabledReason = element.Attributes().Any(attr => attr.Name.LocalName == "DisabledTooltip.Reason");
                    var hasDynamicTip = element.Attributes().Any(attr =>
                        attr.Name.LocalName == "ToolTip.Tip"
                        && attr.Value.Contains("{Binding", StringComparison.Ordinal));
                    var hasExplicitDisableReasonTest = hasDisabledReason || hasDynamicTip;
                    await Assert.That(hasExplicitDisableReasonTest).IsTrue();
                }
            }
        }
    }

    /// <summary>Verifies that all Application references to IAgentRuntime stay centralized in AgentWorkflow and RuntimeService.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ApplicationAiCommunicationIsCentralizedInAgentWorkflowAndRuntimeServiceAsync()
    {
        var root = FindRepositoryRoot();
        var appDir = Path.Combine(root, "src", "DevAgents.Application");
        string[] allowedFiles =
        [
            "AgentWorkflow.cs",
            "RuntimeService.cs",
            "IAgentRuntime.cs",
        ];

        var offenders = Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(file => !allowedFiles.Contains(Path.GetFileName(file), StringComparer.Ordinal)
                && File.ReadAllText(file).Contains("IAgentRuntime", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(appDir, file))
            .ToArray();

        await Assert.That(offenders).IsEmpty();
    }

    /// <summary>Verifies Application services depend on IAgentExecutionGateway rather than concrete AgentWorkflow.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ApplicationServicesDependOnAgentGatewayInsteadOfConcreteAgentWorkflowAsync()
    {
        var root = FindRepositoryRoot();
        var appDir = Path.Combine(root, "src", "DevAgents.Application");
        string[] allowedFolders =
        [
            "Agents",
            "EntryPoints",
        ];

        var offenders = Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
            {
                var rel = Path.GetRelativePath(appDir, file);
                var topFolder = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                return !allowedFolders.Contains(topFolder, StringComparer.Ordinal)
                    && File.ReadAllText(file).Contains("AgentWorkflow", StringComparison.Ordinal);
            })
            .Select(file => Path.GetRelativePath(appDir, file))
            .ToArray();

        await Assert.That(offenders).IsEmpty();
    }

    /// <summary>Verifies that Application services delegate process execution to Infrastructure rather than calling Process.Start directly.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ApplicationLayerDoesNotSpawnProcessesDirectlyAsync()
    {
        var root = FindRepositoryRoot();
        var appDir = Path.Combine(root, "src", "DevAgents.Application");
        var offenders = Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
            {
                var content = File.ReadAllText(file);
                return content.Contains("Process.Start", StringComparison.Ordinal)
                    || content.Contains("ProcessStartInfo", StringComparison.Ordinal);
            })
            .Select(file => Path.GetRelativePath(appDir, file))
            .ToArray();

        await Assert.That(offenders).IsEmpty();
    }

    private static bool IsInMvvmRole(string ns, string role)
    {
        return ns.Equals($"DevAgents.Desktop.{role}", StringComparison.Ordinal)
            || ns.StartsWith($"DevAgents.Desktop.{role}.", StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        return root.FullName;
    }

    [GeneratedRegex(@"^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*[;{]", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NamespaceDeclarationPattern();

    [GeneratedRegex(@"\[\s*""(Loc\.[^""]+)""\s*\]", RegexOptions.CultureInvariant)]
    private static partial Regex LocalizationDictionaryKeyPattern();

    [GeneratedRegex(@"xmlns:([A-Za-z_][A-Za-z0-9_]*)=""[^""]+""", RegexOptions.CultureInvariant)]
    private static partial Regex XmlnsPrefixPattern();

    [GeneratedRegex(@"DynamicResource\s+(Loc\.[A-Za-z0-9_.]+)", RegexOptions.CultureInvariant)]
    private static partial Regex DynamicLocResourcePattern();
}