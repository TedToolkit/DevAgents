// -----------------------------------------------------------------------
// <copyright file="BrandAssetsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Xml.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.EngineeringTools;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Repositories;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Desktop.Controls;
using TedToolkit.DevAgents.Desktop.Prototype.Views;
using TedToolkit.DevAgents.Desktop.ViewModels;
using TedToolkit.DevAgents.Desktop.Views;

namespace TedToolkit.DevAgents.Tests;

internal sealed class BrandAssetsTests
{
    [Test]
    public async Task BrandAssetsAndReadmeReferenceOfficialLogoAsync()
    {
        var root = FindRepositoryRoot();
        var svgFiles = new[]
        {
            "assets/logo.svg",
            "assets/logo-app.svg",
            "assets/logo-tray-mono.svg",
        };

        foreach (var relativePath in svgFiles)
        {
            var fullPath = Path.Combine(root, relativePath);
            await Assert.That(File.Exists(fullPath)).IsTrue();
            var doc = XDocument.Load(fullPath);
            await Assert.That(doc.Root?.Name.LocalName).IsEqualTo("svg");
            await Assert.That(doc.Root?.Attribute("viewBox")?.Value).IsEqualTo("0 0 64 64");
        }

        var pngPath = Path.Combine(root, "assets", "icon.png");
        await Assert.That(File.Exists(pngPath)).IsTrue();
        var pngBytes = await File.ReadAllBytesAsync(pngPath).ConfigureAwait(false);
        byte[] expectedPngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,];
        await Assert.That(pngBytes.Take(8).SequenceEqual(expectedPngHeader)).IsTrue();

        var icoPath = Path.Combine(root, "assets", "icon.ico");
        await Assert.That(File.Exists(icoPath)).IsTrue();
        var icoBytes = await File.ReadAllBytesAsync(icoPath).ConfigureAwait(false);
        byte[] expectedIcoHeader = [0x00, 0x00, 0x01, 0x00,];
        await Assert.That(icoBytes.Take(4).SequenceEqual(expectedIcoHeader)).IsTrue();

        var readme = await File.ReadAllTextAsync(Path.Combine(root, "README.md")).ConfigureAwait(false);
        await Assert.That(readme).Contains("assets/logo.svg");
    }

    [Test]
    [NotInParallel]
    public async Task DesktopWindowsDisplayBrandLogoAndIconAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var workspace = new WorkspaceFixture();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var fixture = new RuntimeFixture();
            using var runtime = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
            using var appearance = new AppearanceFixture().CreateService();
            var agents = new AgentWorkflow(fixture, runtime);
            var repository = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new MissingPassenger());
            var model = new WorkspaceViewModel(agents, repository, new IssueWorkflow(agents, repository), runtime, tools,
                workspace.Service, appearance);

            var mainWindow = new MainWindow() { DataContext = model, };
            await Assert.That(mainWindow.Icon).IsNotNull();
            var mainLogo = mainWindow.FindControl<DevAgentsLogo>("TitleBarLogo");
            await Assert.That(mainLogo).IsNotNull();
            var welcomeLogo = new WorkspaceWelcomeView().FindControl<DevAgentsLogo>("WelcomeLogo");
            await Assert.That(welcomeLogo).IsNotNull();

#pragma warning disable CS0618
            var prototypeWindow = new PrototypeWindow();
            await Assert.That(prototypeWindow.Icon).IsNotNull();
            var prototypeLogo = prototypeWindow.FindControl<DevAgentsLogo>("TitleBarLogo");
            await Assert.That(prototypeLogo).IsNotNull();

            var settingsWindow = new PrototypeSettingsWindow();
            await Assert.That(settingsWindow.Icon).IsNotNull();
#pragma warning restore CS0618

            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark, })
            {
                var logo = new DevAgentsLogo() { Width = 22, Height = 22, };
                var scope = new ThemeVariantScope() { RequestedThemeVariant = variant, Child = logo, };
                scope.Measure(new Size(22, 22));
                await Assert.That(logo.DesiredSize.Width).IsEqualTo(22);
                await Assert.That(logo.DesiredSize.Height).IsEqualTo(22);
            }

            return true;
        }, timeout.Token).ConfigureAwait(false);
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

    private sealed class MissingPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "";
        }
    }
}