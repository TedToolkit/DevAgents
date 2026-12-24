// -----------------------------------------------------------------------
// <copyright file="UpdateStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Updates;
using DevAgents.Infrastructure.Updates;

namespace DevAgents.Tests.Updates;

internal sealed class UpdateStoreTests
{
    [Test]
    public async Task PreferenceAndStateStoresRoundTripAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-stores-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var options = new UpdateFeedOptions(
                UpdateFeedOptions.DefaultReleasesApiUri,
                UpdateFeedOptions.DefaultReleasesPageUri,
                TimeSpan.FromSeconds(10),
                "2026.12.23.0",
                root);
            var prefStore = new UpdatePreferenceStore(options);
            var expectedPref = new ApplicationUpdatePreference(false, UpdateChannel.Prerelease);
            prefStore.Write(expectedPref);
            await Assert.That(prefStore.Read()).IsEqualTo(expectedPref);

            var stateStore = new UpdateStateStore(options);
            stateStore.Write(new("2026.12.24.0", "2026.12.24.1", null));
            stateStore.RecordNotInstalled("File locked");
            var loaded = stateStore.Read();
            await Assert.That(loaded.InstallingVersion).IsEqualTo("2026.12.24.1");
            await Assert.That(loaded.NotInstalledReason).IsEqualTo("File locked");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}