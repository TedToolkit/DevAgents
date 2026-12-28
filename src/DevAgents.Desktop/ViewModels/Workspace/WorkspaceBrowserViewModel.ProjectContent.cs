// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.ProjectContent.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private static readonly SemaphoreSlim _backgroundPreloadGate = CreatePreloadGate();

    private static SemaphoreSlim CreatePreloadGate()
    {
        var count = Math.Clamp(Environment.ProcessorCount / 2, 3, 6);
        return new(count, count);
    }

    private static IReadOnlyList<T> RetainEquivalentRows<T, TKey>(IReadOnlyList<T>? previous, IReadOnlyList<T> current,
        Func<T, TKey> key, JsonTypeInfo<T> type, Func<T, T, bool>? equivalent = null)
        where T : class
        where TKey : notnull
    {
        if (previous is not { Count: > 0, })
        {
            return current;
        }

        if (current.Count == 0)
        {
            return current;
        }

        var existing = new Dictionary<TKey, T>(previous.Count);
        foreach (var item in previous)
        {
            existing[key(item)] = item;
        }

        var result = new T[current.Count];
        var allUnchanged = previous.Count == current.Count;
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < current.Count; i++)
        {
            var item = current[i];
            if (existing.TryGetValue(key(item), out var old)
                && (ReferenceEquals(old, item) || comparer.Equals(old, item)
                    || (equivalent is not null
                        ? equivalent(old, item)
                        : JsonSerializer.SerializeToUtf8Bytes(old, type).AsSpan()
                            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(item, type)))))
            {
                result[i] = old;
                if (allUnchanged && !ReferenceEquals(old, previous[i]))
                {
                    allUnchanged = false;
                }
            }
            else
            {
                result[i] = item;
                allUnchanged = false;
            }
        }

        return allUnchanged ? previous : result;
    }

    private void PublishCachedProjectContent()
    {
        if (_activeProjectPage is not { } page)
        {
            return;
        }

        ApplyIssueOptions(page.IssueOptions.Value);
        if (page.Tasks.Value is { } tasks)
        {
            ApplyTaskData(tasks);
        }

        ManagedIssues = page.ManagedIssues.Value ?? [];
        Reviews = page.Reviews.Value ?? [];
        if (SelectedProject is not { } project)
        {
            return;
        }

        IssueStatus = page.HasFilterResult ? "" : Localization.Issues.SyncPending;
        if (!page.HasFilterResult)
        {
            return;
        }

        UpdateIssueStatus(project);
    }

    private async Task ReadProjectContentAsync<T>(ProjectPageViewModel page, ProjectRegistration registration,
        ProjectPageViewModel.ReadSlot<T> slot, string diagnosticSource, Func<Task<T>> read, bool reuse, Action<T> publish,
        WorkspaceProjectEntry? targetEntry = null, bool requireOpenWorkspaceState = true, bool isBackgroundPreload = false)
        where T : class
    {
        var root = RootDirectory;
        var workspaceGeneration = _workspaceGeneration;
        var authorityVersion = page.AuthorityVersion;
        var entry = targetEntry ?? SelectedEntry;
        bool IsCurrentPage()
        {
            return IsCurrentProjectPage(page, authorityVersion, root, registration);
        }

        void RecordReadDiagnostic(string? message)
        {
            if (entry is null || page.AuthorityVersion != authorityVersion
                || !page.Diagnostics.SetAction(diagnosticSource, message, DiagnosticSeverity.Error))
            {
                return;
            }

            entry.RefreshDiagnostics();
            RefreshScopeDiagnostics();
        }

        var readVersion = slot.Version;
        try
        {
            var flight = slot.ReadAsync(async () =>
            {
                if (isBackgroundPreload)
                {
                    await _backgroundPreloadGate.WaitAsync(_windowCancellation).ConfigureAwait(false);
                }

                try
                {
                    if (requireOpenWorkspaceState)
                    {
                        RequireProjectReadScope(root, registration, workspaceGeneration);
                    }

                    var data = await read().ConfigureAwait(false);
                    if (requireOpenWorkspaceState)
                    {
                        RequireProjectReadScope(root, registration, workspaceGeneration);
                    }

                    return data;
                }
                finally
                {
                    if (isBackgroundPreload)
                    {
                        _backgroundPreloadGate.Release();
                    }
                }
            }, reuse);
            readVersion = slot.Version;
            var result = await flight.ConfigureAwait(true);
            if (result is not null && readVersion == slot.Version)
            {
                if (slot.SuccessfulVersion == readVersion)
                {
                    RecordReadDiagnostic(null);
                }

                if (IsCurrentPage())
                {
                    publish(result);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or JsonException or OperationCanceledException)
        {
            if (readVersion == slot.Version && (workspaceGeneration == _workspaceGeneration || !requireOpenWorkspaceState)
                && IsCurrentPage())
            {
                RecordReadDiagnostic(exception.Message);
            }
        }
    }

    private void RequireProjectReadScope(string? root, ProjectRegistration registration, long workspaceGeneration)
    {
        var state = _workspace.State;
        if (workspaceGeneration == Interlocked.Read(ref _workspaceGeneration) && SameWorkspacePath(state.Root, root)
            && state.Projects.Any(project => project.Registration.Identity == registration.Identity
                && project.Registration.ProjectStateId == registration.ProjectStateId
                && project.Registration.ConnectionId == registration.ConnectionId
                && project.Registration.ConnectionAccountId == registration.ConnectionAccountId))
        {
            return;
        }

        throw new OperationCanceledException("The Project content scope changed.");
    }
}