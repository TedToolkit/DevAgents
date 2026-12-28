// -----------------------------------------------------------------------
// <copyright file="NotificationCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Notifications;

[Singleton]
public sealed partial class NotificationCoordinator : INotificationService, IDisposable
{
    private const int MAX_ATTEMPTS = 3;

    private static readonly TimeSpan _sendTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan _blockerCooldown = TimeSpan.FromHours(1);

    private static readonly TimeSpan _workerPollInterval = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan _digestCheckInterval = TimeSpan.FromSeconds(30);

    private readonly INotificationSettingsStore _store;

    private readonly IHostCredentialStore _credentials;

    private readonly IAgentActivityService _activity;

    private readonly IReadOnlyList<INotificationChannel> _channels;

    private readonly TimeProvider _time;

    private readonly TimeZoneInfo _localTimeZone;

    private readonly ILogger<NotificationCoordinator>? _logger;

    private readonly SemaphoreSlim _stateGate = new(1);

    private readonly object _bufferLock = new();

    private readonly HashSet<Guid> _seenMessageIds = [];

    private readonly List<BufferedAlert> _bufferedAlerts = [];

    private readonly Dictionary<string, (DateTimeOffset SentAtUtc, NotificationAlertEntry Entry)> _recentBlockers =
        new(StringComparer.Ordinal);

    private readonly Channel<NotificationDispatchItem> _dispatchChannel = Channel.CreateBounded<NotificationDispatchItem>(
        new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });

    private readonly CancellationTokenSource _disposeCts = new();

    private readonly Task _workerTask;

    private NotificationSettingsState _state;

    private bool _isWindowFocused;

    private DateTimeOffset _lastDigestCheckUtc;

    private int _disposed;

    public NotificationCoordinator(
        INotificationSettingsStore store,
        IHostCredentialStore credentials,
        IAgentActivityService activity,
        IEnumerable<INotificationChannel> channels,
        TimeProvider? time = null,
        TimeZoneInfo? localTimeZone = null,
        ILogger<NotificationCoordinator>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(channels);
        _store = store;
        _credentials = credentials;
        _activity = activity;
        _channels = [.. channels,];
        _time = time ?? TimeProvider.System;
        _localTimeZone = localTimeZone ?? TimeZoneInfo.Local;
        _logger = logger;

        var settings = new NotificationSettings();
        string? error = null;
        try
        {
            settings = NormalizeSettings(store.Read());
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            error = "Could not read notification settings.";
        }

        _state = new(settings, settings.EffectiveEmail.CredentialId is not null, null, error);
        foreach (var existing in _activity.State.Messages)
        {
            _seenMessageIds.Add(existing.Id);
        }

        _activity.Changed += OnActivityChanged;
        _workerTask = Task.Run(() => RunWorkerAsync(_disposeCts.Token));
        _ = RefreshCredentialPresenceAsync();
    }

    public event EventHandler<NotificationSettingsChangedEventArgs>? Changed;

    public NotificationSettingsState State
    {
        get
        {
            return Volatile.Read(ref _state);
        }
    }

    public async Task<NotificationSettingsState> UpdateSettingsAsync(
        NotificationSettings settings,
        string? newSecret = null,
        bool clearSecret = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var normalized = NormalizeSettings(settings);
            var email = normalized.EffectiveEmail;
            var currentCredId = _state.Settings.EffectiveEmail.CredentialId;
            var targetCredId = email.CredentialId ?? currentCredId;
            var hasStoredCredential = _state.HasStoredCredential;

            if (clearSecret)
            {
                if (targetCredId is { } idToDelete)
                {
                    await _credentials.DeleteAsync(idToDelete, cancellationToken).ConfigureAwait(false);
                }

                targetCredId = null;
                hasStoredCredential = false;
            }
            else if (!string.IsNullOrEmpty(newSecret))
            {
                var idToSave = targetCredId ?? Guid.NewGuid();
                await _credentials.SaveAsync(idToSave, newSecret, allowSessionOnly: false, cancellationToken).ConfigureAwait(false);
                targetCredId = idToSave;
                hasStoredCredential = true;
            }
            else if (targetCredId is { } existingId)
            {
                hasStoredCredential = await _credentials.ReadAsync(existingId, cancellationToken).ConfigureAwait(false) is not null;
            }
            else
            {
                hasStoredCredential = false;
            }

            normalized = normalized with
            {
                Email = email with { CredentialId = targetCredId, },
            };

            try
            {
                _store.Write(normalized);
                return PublishState(new(normalized, hasStoredCredential, _state.LastEmailDelivery, null));
            }
            catch (Exception exception) when (IsPersistenceFailure(exception))
            {
                return PublishState(new(_state.Settings, _state.HasStoredCredential, _state.LastEmailDelivery,
                    "Could not save notification settings. Retry the change."));
            }
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public async Task<NotificationSettingsState> SetProjectOverrideAsync(
        Guid projectStateId,
        NotificationProjectOverrideMode mode,
        CancellationToken cancellationToken = default)
    {
        if (projectStateId == Guid.Empty)
        {
            return State;
        }

        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = _state.Settings;
            var nextOverrides = current.ProjectOverrides is { Count: > 0, }
                ? new Dictionary<Guid, NotificationProjectOverrideMode>(current.ProjectOverrides)
                : [];
            if (mode == NotificationProjectOverrideMode.Inherit)
            {
                nextOverrides.Remove(projectStateId);
            }
            else
            {
                nextOverrides[projectStateId] = mode;
            }

            var updated = current with
            {
                ProjectOverrides = nextOverrides.Count == 0 ? null : nextOverrides,
            };

            try
            {
                _store.Write(updated);
                return PublishState(_state with { Settings = updated, Error = null, });
            }
            catch (Exception exception) when (IsPersistenceFailure(exception))
            {
                return PublishState(_state with { Error = "Could not save notification settings. Retry the change.", });
            }
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public async Task<NotificationTestResult> SendTestEmailAsync(
        NotificationSettings? draftSettings = null,
        string? draftSecret = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveSettings = NormalizeSettings(draftSettings ?? State.Settings);
        var secret = await ResolveSecretAsync(effectiveSettings, draftSecret, cancellationToken).ConfigureAwait(false);
        var item = NotificationEmailTemplateRenderer.RenderTestEmail(_time.GetUtcNow());
        var result = await SendToChannelAsync(NotificationChannelKind.Email, item, effectiveSettings, secret, cancellationToken)
            .ConfigureAwait(false);
        await RecordDeliveryOutcomeAsync(result, cancellationToken).ConfigureAwait(false);
        return new(result.Succeeded, result.Message, result.DiagnosticDetail);
    }

    public async Task<NotificationTestResult> SendDigestNowAsync(CancellationToken cancellationToken = default)
    {
        var currentState = State;
        var settings = currentState.Settings;
        var nowUtc = _time.GetUtcNow();
        var item = BuildDigestItem(settings, nowUtc, ignoreSkipWhenEmpty: true);
        if (item is null)
        {
            return new(true, "No activity to include in digest.");
        }

        var secret = await ResolveSecretAsync(settings, null, cancellationToken).ConfigureAwait(false);
        var result = await SendToChannelAsync(NotificationChannelKind.Email, item, settings, secret, cancellationToken)
            .ConfigureAwait(false);
        await RecordDeliveryOutcomeAsync(result, cancellationToken).ConfigureAwait(false);
        if (result.Succeeded)
        {
            await UpdateDigestLastSentAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        }

        return new(result.Succeeded, result.Message, result.DiagnosticDetail);
    }

    public void SetWindowFocused(bool isFocused)
    {
        Volatile.Write(ref _isWindowFocused, isFocused);
    }

    public Task NotifyOperationalBlockerAsync(
        NotificationOperationalBlocker blocker,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blocker);
        cancellationToken.ThrowIfCancellationRequested();
        var settings = State.Settings;
        if (!NotificationEventClassifier.IsCategoryAllowed(settings, blocker.ProjectStateId, NotificationEventCategory.OperationalBlocker))
        {
            return Task.CompletedTask;
        }

        var nowUtc = _time.GetUtcNow();
        var entry = NotificationEmailTemplateRenderer.FromOperationalBlocker(blocker, nowUtc);
        lock (_bufferLock)
        {
            if (_recentBlockers.TryGetValue(blocker.Key, out var previous)
                && nowUtc - previous.SentAtUtc < _blockerCooldown)
            {
                _recentBlockers[blocker.Key] = (previous.SentAtUtc, entry);
                return Task.CompletedTask;
            }

            _recentBlockers[blocker.Key] = (nowUtc, entry);
            var eligibleAt = nowUtc.AddSeconds(Math.Clamp(settings.GracePeriodSeconds, 0, 600));
            _bufferedAlerts.Add(new(entry, nowUtc, eligibleAt));
        }

        return Task.CompletedTask;
    }

    internal async Task ProcessPendingCycleAsync(CancellationToken cancellationToken)
    {
        var state = State;
        var settings = state.Settings;
        var nowUtc = _time.GetUtcNow();

        if (settings.Enabled && settings.EffectiveEmail.Enabled)
        {
            var readyBatch = CollectReadyBatch(settings, nowUtc);
            if (readyBatch.Count > 0)
            {
                var item = NotificationEmailTemplateRenderer.RenderCoalescedAlerts(readyBatch, settings.PrivacyLevel, nowUtc);
                await _dispatchChannel.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
            }

            if (nowUtc - _lastDigestCheckUtc >= _digestCheckInterval || _lastDigestCheckUtc == default)
            {
                _lastDigestCheckUtc = nowUtc;
                if (NotificationDigestScheduleEvaluator.IsDue(nowUtc, _localTimeZone, settings.EffectiveDigest))
                {
                    var digestItem = BuildDigestItem(settings, nowUtc, ignoreSkipWhenEmpty: false);
                    await UpdateDigestLastSentAsync(nowUtc, cancellationToken).ConfigureAwait(false);
                    if (digestItem is not null)
                    {
                        await _dispatchChannel.Writer.WriteAsync(digestItem, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }
        else
        {
            lock (_bufferLock)
            {
                _bufferedAlerts.Clear();
            }
        }

        while (_dispatchChannel.Reader.TryRead(out var dispatchItem))
        {
            await DispatchWithRetryAsync(dispatchItem, cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _activity.Changed -= OnActivityChanged;
        _dispatchChannel.Writer.TryComplete();
        _disposeCts.Cancel();
        try
        {
            _workerTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        _disposeCts.Dispose();
        _stateGate.Dispose();
    }

    private void OnActivityChanged(object? sender, AgentActivityStateChangedEventArgs args)
    {
        var settings = State.Settings;
        var nowUtc = _time.GetUtcNow();
        var grace = TimeSpan.FromSeconds(Math.Clamp(settings.GracePeriodSeconds, 0, 600));

        lock (_bufferLock)
        {
            foreach (var message in args.State.Messages)
            {
                if (!_seenMessageIds.Add(message.Id))
                {
                    continue;
                }

                if (message.IsSample || !settings.Enabled || !settings.EffectiveEmail.Enabled)
                {
                    continue;
                }

                var category = NotificationEventClassifier.Classify(message);
                if (!NotificationEventClassifier.IsCategoryAllowed(settings, message.Target.ProjectStateId, category))
                {
                    continue;
                }

                var entry = NotificationEmailTemplateRenderer.FromActivityMessage(message, category);
                _bufferedAlerts.Add(new(entry, nowUtc, nowUtc + grace));
            }
        }
    }

    private List<NotificationAlertEntry> CollectReadyBatch(NotificationSettings settings, in DateTimeOffset nowUtc)
    {
        var currentUtc = nowUtc;
        var messages = _activity.State.Messages;
        var resolvedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var message in messages)
        {
            if (string.IsNullOrWhiteSpace(message.ReplacementKey))
            {
                continue;
            }

            if (message.IsRead || message.Attention is AgentActivityAttention.Resolved or AgentActivityAttention.Superseded)
            {
                resolvedKeys.Add(message.ReplacementKey);
            }
        }

        var localNow = TimeZoneInfo.ConvertTime(nowUtc, _localTimeZone);
        var inQuietHours = NotificationQuietHoursEvaluator.IsInQuietHours(localNow, settings.EffectiveQuietHours);
        var isFocused = settings.SuppressWhenWindowFocused && Volatile.Read(ref _isWindowFocused);
        var coalesceWindow = TimeSpan.FromSeconds(Math.Clamp(settings.CoalesceWindowSeconds, 0, 300));

        lock (_bufferLock)
        {
            if (_bufferedAlerts.Count == 0)
            {
                return [];
            }

            _bufferedAlerts.RemoveAll(item =>
                !string.IsNullOrWhiteSpace(item.Entry.ReplacementKey)
                && resolvedKeys.Contains(item.Entry.ReplacementKey));

            if (_bufferedAlerts.Count == 0)
            {
                return [];
            }

            if (isFocused || inQuietHours)
            {
                _bufferedAlerts.RemoveAll(item => currentUtc >= item.EligibleAtUtc);
                return [];
            }

            var hasMatureEntry = _bufferedAlerts.Any(item =>
                currentUtc >= item.EligibleAtUtc && currentUtc >= item.EnqueuedAtUtc + coalesceWindow);
            if (!hasMatureEntry)
            {
                return [];
            }

            var ready = new List<NotificationAlertEntry>();
            for (var i = _bufferedAlerts.Count - 1; i >= 0; i--)
            {
                if (currentUtc >= _bufferedAlerts[i].EligibleAtUtc)
                {
                    ready.Add(_bufferedAlerts[i].Entry);
                    _bufferedAlerts.RemoveAt(i);
                }
            }

            ready.Reverse();
            return ready;
        }
    }

    private NotificationDispatchItem? BuildDigestItem(
        NotificationSettings settings,
        in DateTimeOffset nowUtc,
        bool ignoreSkipWhenEmpty)
    {
        var sinceUtc = settings.EffectiveDigest.LastSentAtUtc ?? DateTimeOffset.MinValue;
        var actionRequired = new List<NotificationAlertEntry>();
        var completed = new List<NotificationAlertEntry>();
        var failedOrBlocked = new List<NotificationAlertEntry>();

        foreach (var message in _activity.State.Messages)
        {
            if (message.IsSample)
            {
                continue;
            }

            var category = NotificationEventClassifier.Classify(message);
            if (settings.ProjectOverrides is not null
                && settings.ProjectOverrides.TryGetValue(message.Target.ProjectStateId, out var overrideMode)
                && overrideMode == NotificationProjectOverrideMode.Muted)
            {
                continue;
            }

            if (message.Attention == AgentActivityAttention.ActionRequired && !message.IsRead)
            {
                var entry = NotificationEmailTemplateRenderer.FromActivityMessage(
                    message,
                    NotificationEventCategory.ActionRequired);
                actionRequired.Add(entry);
                continue;
            }

            if (message.Timestamp <= sinceUtc)
            {
                continue;
            }

            if (category == NotificationEventCategory.TaskCompleted)
            {
                completed.Add(NotificationEmailTemplateRenderer.FromActivityMessage(message, category));
            }
            else if (category == NotificationEventCategory.TaskFailed)
            {
                failedOrBlocked.Add(NotificationEmailTemplateRenderer.FromActivityMessage(message, category));
            }
        }

        lock (_bufferLock)
        {
            foreach (var blocker in _recentBlockers.Values)
            {
                if (blocker.SentAtUtc > sinceUtc)
                {
                    failedOrBlocked.Add(blocker.Entry);
                }
            }
        }

        var total = actionRequired.Count + completed.Count + failedOrBlocked.Count;
        if (total == 0 && !ignoreSkipWhenEmpty && settings.EffectiveDigest.SkipWhenEmpty)
        {
            return null;
        }

        return NotificationEmailTemplateRenderer.RenderDigest(
            actionRequired,
            completed,
            failedOrBlocked,
            settings.PrivacyLevel,
            nowUtc);
    }

    private async Task RunWorkerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingCycleAsync(cancellationToken).ConfigureAwait(false);
                await Task.Delay(_workerPollInterval, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (IsWorkerIterationFailure(exception))
            {
                if (_logger is not null)
                {
                    LogWorkerIterationFailed(_logger, exception);
                }
            }
        }
    }

    private async Task DispatchWithRetryAsync(NotificationDispatchItem item, CancellationToken cancellationToken)
    {
        var currentSettings = State.Settings;
        var secret = await ResolveSecretAsync(currentSettings, null, cancellationToken).ConfigureAwait(false);
        var result = new NotificationChannelSendResult(false, "No email notification channel registered.");

        for (var attempt = 1; attempt <= MAX_ATTEMPTS; attempt++)
        {
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(_sendTimeout);
            result = await SendToChannelAsync(NotificationChannelKind.Email, item, currentSettings, secret, attemptCts.Token)
                .ConfigureAwait(false);
            if (result.Succeeded || !result.IsTransientFailure || attempt == MAX_ATTEMPTS)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, attempt)), _time, cancellationToken).ConfigureAwait(false);
        }

        await RecordDeliveryOutcomeAsync(result, cancellationToken).ConfigureAwait(false);
    }

    private async Task<NotificationChannelSendResult> SendToChannelAsync(
        NotificationChannelKind kind,
        NotificationDispatchItem item,
        NotificationSettings settings,
        string? secret,
        CancellationToken cancellationToken)
    {
        var channel = _channels.FirstOrDefault(candidate => candidate.Kind == kind);
        if (channel is null)
        {
            return new(false, $"Notification channel '{kind}' is not available.");
        }

        return await channel.SendAsync(item, settings, secret, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> ResolveSecretAsync(
        NotificationSettings settings,
        string? draftSecret,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(draftSecret))
        {
            return draftSecret;
        }

        if (settings.EffectiveEmail.CredentialId is not { } credentialId)
        {
            return null;
        }

        var credential = await _credentials.ReadAsync(credentialId, cancellationToken).ConfigureAwait(false);
        return credential?.Token;
    }

    private async Task RecordDeliveryOutcomeAsync(NotificationChannelSendResult result, CancellationToken cancellationToken)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            var previous = _state.LastEmailDelivery;
            var status = new NotificationDeliveryStatus(
                now,
                result.Succeeded ? now : previous?.LastSuccessAtUtc,
                result.Succeeded,
                result.Succeeded ? null : result.Message);
            PublishState(_state with { LastEmailDelivery = status, });
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task UpdateDigestLastSentAsync(DateTimeOffset sentAtUtc, CancellationToken cancellationToken)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = _state.Settings;
            var updated = current with
            {
                Digest = current.EffectiveDigest with { LastSentAtUtc = sentAtUtc, },
            };
            try
            {
                _store.Write(updated);
                PublishState(_state with { Settings = updated, Error = null, });
            }
            catch (Exception exception) when (IsPersistenceFailure(exception))
            {
                PublishState(_state with { Settings = updated, Error = "Could not persist digest timestamp.", });
            }
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task RefreshCredentialPresenceAsync()
    {
        var credId = State.Settings.EffectiveEmail.CredentialId;
        if (credId is null)
        {
            return;
        }

        try
        {
            var exists = await _credentials.ReadAsync(credId.Value, _disposeCts.Token).ConfigureAwait(false) is not null;
            if (exists == State.HasStoredCredential)
            {
                return;
            }

            await _stateGate.WaitAsync(_disposeCts.Token).ConfigureAwait(false);
            try
            {
                PublishState(_state with { HasStoredCredential = exists, });
            }
            finally
            {
                _stateGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            if (_logger is not null)
            {
                LogCredentialCheckFailed(_logger, exception);
            }
        }
    }

    private NotificationSettingsState PublishState(NotificationSettingsState state)
    {
        Volatile.Write(ref _state, state);
        Changed?.Invoke(this, new(state));
        return state;
    }

    private static NotificationSettings NormalizeSettings(NotificationSettings settings)
    {
        var email = settings.EffectiveEmail;
        var quiet = settings.EffectiveQuietHours;
        var digest = settings.EffectiveDigest;
        var normalizedOverrides = settings.ProjectOverrides is { Count: > 0, }
            ? settings.ProjectOverrides
                .Where(pair => pair.Key != Guid.Empty && pair.Value != NotificationProjectOverrideMode.Inherit)
                .ToDictionary(pair => pair.Key, pair => pair.Value)
            : null;
        return settings with
        {
            GracePeriodSeconds = Math.Clamp(settings.GracePeriodSeconds, 0, 600),
            CoalesceWindowSeconds = Math.Clamp(settings.CoalesceWindowSeconds, 0, 300),
            Email = email with
            {
                SmtpHost = email.SmtpHost.Trim(),
                SmtpPort = Math.Clamp(email.SmtpPort <= 0 ? 587 : email.SmtpPort, 1, 65535),
                Username = email.Username.Trim(),
                FromAddress = email.FromAddress.Trim(),
                FromDisplayName = string.IsNullOrWhiteSpace(email.FromDisplayName) ? "DevAgents" : email.FromDisplayName.Trim(),
                ToAddress = email.ToAddress.Trim(),
                ResendApiEndpoint = string.IsNullOrWhiteSpace(email.ResendApiEndpoint)
                    ? "https://api.resend.com/emails"
                    : email.ResendApiEndpoint.Trim(),
            },
            QuietHours = quiet with
            {
                StartHour = Math.Clamp(quiet.StartHour, 0, 23),
                StartMinute = Math.Clamp(quiet.StartMinute, 0, 59),
                EndHour = Math.Clamp(quiet.EndHour, 0, 23),
                EndMinute = Math.Clamp(quiet.EndMinute, 0, 59),
            },
            Digest = digest with
            {
                LocalHour = Math.Clamp(digest.LocalHour, 0, 23),
                LocalMinute = Math.Clamp(digest.LocalMinute, 0, 59),
            },
            ProjectOverrides = normalizedOverrides is { Count: > 0, } ? normalizedOverrides : null,
        };
    }

    private static bool IsWorkerIterationFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or HttpRequestException or TaskCanceledException;
    }

    private static bool IsPersistenceFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    }

    [Singleton<INotificationService>]
    internal static INotificationService AsContract(NotificationCoordinator service)
    {
        return service;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification worker iteration failed.")]
    private static partial void LogWorkerIterationFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not verify stored notification credential.")]
    private static partial void LogCredentialCheckFailed(ILogger logger, Exception exception);

    private sealed record BufferedAlert(
        NotificationAlertEntry Entry,
        DateTimeOffset EnqueuedAtUtc,
        DateTimeOffset EligibleAtUtc);
}