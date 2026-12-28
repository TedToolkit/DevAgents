# Add local-first Notification system with BYO Email alerts and scheduled activity digests

- Source: [DevAgents Issue #103](https://github.com/TedToolkit/DevAgents/issues/103)
- Baseline: `development`

## Goal

Introduce a deterministic, channel-agnostic **Notification** subsystem (`INotificationService`, `INotificationChannel`, `NotificationCoordinator`) and ship **Bring-Your-Own (BYO) Email** as the first delivery channel for off-screen instant alerts and scheduled activity digests.

## Scope

### Contracts & Application
- `DevAgents.Application.Contracts`: `NotificationChannelKind`, `EmailProviderPreset`, `EmailSmtpSecurityMode`, `NotificationPrivacyLevel`, `NotificationDigestFrequency`, `NotificationProjectOverrideMode`, `NotificationEventCategory`, `EmailNotificationSettings`, `NotificationQuietHoursSettings`, `NotificationDigestSettings`, `NotificationSettings`, `NotificationDeliveryStatus`, `NotificationSettingsState`, `NotificationSettingsChangedEventArgs`, `NotificationTestResult`, `NotificationOperationalBlocker`, and `INotificationService`.
- `DevAgents.Application`: `INotificationSettingsStore`, `INotificationChannel`, `NotificationEventClassifier`, `NotificationQuietHoursEvaluator`, `NotificationDigestScheduleEvaluator`, `NotificationEmailTemplateRenderer`, and `NotificationCoordinator` (subscribing to `IAgentActivityService.Changed`, with window-focus suppression, `ReplacementKey` grace-period auto-cancellation, burst coalescing, quiet hours, operational blocker deduplication, bounded async `Channel<T>` dispatch with exponential backoff retries, and deterministic scheduled digests).

### Infrastructure & Composition
- `DevAgents.Infrastructure`: `NotificationSettingsStoreOptions`, `NotificationSettingsJsonContext` (source-generated Native AOT JSON), `NotificationSettingsStore` (`AtomicJsonFile`), `MailKitSmtpTransportClient`, `ResendEmailJsonContext`, and `EmailNotificationChannel` (SMTP presets + Custom SMTP + optional Resend HTTP API, storing secrets exclusively in `IHostCredentialStore`).
- `DevAgents`: register `NotificationSettingsStoreOptions` (`notifications.json`) in `DevAgentsComposition`.

### Desktop & Localization
- `DevAgents.Desktop`: `Notifications` section in `RuntimeSettingsView` (`WorkspaceViewModel.Notifications.cs`), `MainWindow` focus synchronization, `ScopeSettingsViewModel` / `WorkspaceBrowserView` per-project mute/override (`InheritedSettingRow`), and all 10 localization files + `DesktopLocalizationResources`.

## Guardrails (ADR-002)
- Notifications are triggered exclusively by deterministic host software and are never exposed as AI Agent tools.
- Outbound emails are read-only awareness triggers; Desktop Chat remains the single human approval surface.

## Verification
- TUnit unit and headless Desktop tests in `tests/DevAgents.Tests/Notifications/`.
- `dotnet format whitespace --verify-no-changes`, `dotnet format style --verify-no-changes`, `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`, and trim/AOT analyzer verification.