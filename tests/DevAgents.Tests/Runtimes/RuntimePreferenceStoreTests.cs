// -----------------------------------------------------------------------
// <copyright file="RuntimePreferenceStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Agents;

namespace DevAgents.Tests;

internal sealed class RuntimePreferenceStoreTests
{
    /// <summary>First-run defaults and explicit non-secret selected preferences survive reopening the atomic file store.</summary>
    [Test]
    public async Task PreferencesRoundTripAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "runtime.json");
        try
        {
            var store = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path));
            await Assert.That(store.Read()).IsEqualTo(new RuntimePreference());
            var preference = new RuntimePreference(RuntimeKind.Codex, "selected-model", "high", AllowCreditsOverage: true);
            store.Write(preference);
            await Assert.That(new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path)).Read()).IsEqualTo(preference);
            await Assert.That(Directory.GetFiles(root).Length).IsEqualTo(1);

            await File.WriteAllTextAsync(path, """{"runtime":0,"modelId":"legacy-model","reasoningEffort":"medium"}""")
                .ConfigureAwait(false);
            var legacy = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path)).Read();
            await Assert.That(legacy.ModelId).IsEqualTo("legacy-model");
            await Assert.That(legacy.AllowCreditsOverage).IsFalse();
            await Assert.That(legacy.Priority).IsNull();

            var pin = new PreferredUsageWindow(Guid.NewGuid(), "gemini", "Daily", RuntimeFixture.ObservedAt.AddDays(1));
            var priority = new ProviderPriority(RuntimeKind.Gemini, pin);
            store.Write(preference with { Priority = priority, });
            var saved = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path)).Read().Priority;
            await Assert.That(saved?.PreferredProvider).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(saved?.Temporary).IsEqualTo(pin);

            var acpProfile = new RuntimeAccountProfile(
                Guid.NewGuid(),
                RuntimeKind.Acp,
                BillingMode: RuntimeBillingMode.UserManaged,
                DisplayName: "Pi",
                Executable: "pi-acp",
                Arguments: ["--stdio",],
                UserManagedBillingAcknowledged: true);
            var acpPreference = new RuntimePreference(
                RuntimeKind.Acp,
                SelectedProfileId: acpProfile.Id,
                Profiles: [acpProfile,]);
            store.Write(acpPreference);
            var roundTripped = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path)).Read();
            await Assert.That(roundTripped.Runtime).IsEqualTo(RuntimeKind.Acp);
            await Assert.That(roundTripped.Profiles).IsNotNull();
            await Assert.That(roundTripped.Profiles![0].Executable).IsEqualTo("pi-acp");
            await Assert.That(roundTripped.Profiles![0].BillingMode).IsEqualTo(RuntimeBillingMode.UserManaged);
            await Assert.That(roundTripped.Profiles![0].UserManagedBillingAcknowledged).IsTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    /// <summary>Existing invalid settings are not silently treated as a missing first-run file.</summary>
    [Test]
    [Arguments("{")]
    [Arguments("{}")]
    [Arguments("{\"runtime\":999,\"modelId\":null,\"reasoningEffort\":null}")]
    public async Task InvalidPreferencesAreRejectedAsync(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
            var store = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path));
            await Assert.That(() => store.Read()).Throws<JsonException>();
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>An occupied destination causes write failure and preserves its existing contents.</summary>
    [Test]
    public async Task FailedWritePreservesDestinationAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "runtime.json");
        Directory.CreateDirectory(path);
        try
        {
            var sentinel = Path.Combine(path, "sentinel");
            await File.WriteAllTextAsync(sentinel, "untouched").ConfigureAwait(false);
            var store = new RuntimePreferenceStore(new RuntimePreferenceStoreOptions(path));
            await Assert.That(() => store.Write(new RuntimePreference())).ThrowsException();
            await Assert.That(await File.ReadAllTextAsync(sentinel).ConfigureAwait(false)).IsEqualTo("untouched");
            await Assert.That(Directory.GetFiles(root).Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}