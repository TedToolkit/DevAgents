// -----------------------------------------------------------------------
// <copyright file="DesktopPreferenceServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Desktop;
using DevAgents.Infrastructure.Desktop;

namespace DevAgents.Tests;

internal sealed class DesktopPreferenceServiceTests
{
    [Test]
    public async Task SetPreferencePersistsAndRaisesChangedEventAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-desktop-pref-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "desktop.json");
        try
        {
            var store = new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path));
            using var service = new DesktopPreferenceService(store);
            await Assert.That(service.State.Preference.CloseToTray).IsTrue();
            await Assert.That(service.State.PreferenceError).IsNull();

            var raised = new List<DesktopPreferenceChangedEventArgs>();
            service.Changed += (_, args) => raised.Add(args);

            var updated = await service.SetPreferenceAsync(new DesktopPreference(false), CancellationToken.None).ConfigureAwait(false);
            await Assert.That(updated.Preference.CloseToTray).IsFalse();
            await Assert.That(updated.PreferenceError).IsNull();
            await Assert.That(raised.Count).IsEqualTo(1);
            await Assert.That(raised[0].State).IsEqualTo(updated);

            using var reopened = new DesktopPreferenceService(new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path)));
            await Assert.That(reopened.State.Preference.CloseToTray).IsFalse();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task ReadAndWriteFailuresReportErrorsAndPreserveStateAsync()
    {
        var store = new FaultyDesktopPreferenceStore() { ThrowOnRead = true, };
        using var service = new DesktopPreferenceService(store);
        await Assert.That(service.State.Preference.CloseToTray).IsTrue();
        await Assert.That(service.State.PreferenceError).IsNotNull();

        store.ThrowOnWrite = true;
        var failed = await service.SetPreferenceAsync(new DesktopPreference(false), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failed.Preference.CloseToTray).IsTrue();
        await Assert.That(failed.PreferenceError).IsNotNull();

        store.ThrowOnWrite = false;
        var recovered = await service.SetPreferenceAsync(new DesktopPreference(false), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(recovered.Preference.CloseToTray).IsFalse();
        await Assert.That(recovered.PreferenceError).IsNull();
    }

    private sealed class FaultyDesktopPreferenceStore : IDesktopPreferenceStore
    {
        private DesktopPreference _value = new();

        public bool ThrowOnRead { get; set; }

        public bool ThrowOnWrite { get; set; }

        public DesktopPreference Read()
        {
            if (ThrowOnRead)
            {
                throw new JsonException("Corrupt desktop preference.");
            }

            return _value;
        }

        public void Write(DesktopPreference preference)
        {
            if (ThrowOnWrite)
            {
                throw new IOException("Disk unavailable.");
            }

            _value = preference;
        }
    }
}