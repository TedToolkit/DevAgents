// -----------------------------------------------------------------------
// <copyright file="GitHubDeviceAuthClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IGitHubDeviceAuthClient>]
public sealed class GitHubDeviceAuthClient : IGitHubDeviceAuthClient, IDisposable
{
    private readonly string? _clientId;

    private readonly string _scope;

    private readonly Uri _oauthBaseUri;

    private readonly TimeProvider _time;

    private readonly HttpClientHandler _httpHandler;

    private readonly HttpClient _httpClient;

    public GitHubDeviceAuthClient(
        GitHubDeviceAuthOptions options,
        TimeProvider time,
        IOptions<ProviderClientOptions>? providerOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        var effectiveProvider = providerOptions?.Value ?? new();
        _clientId = string.IsNullOrWhiteSpace(options.ClientId) ? null : options.ClientId.Trim();
        _scope = string.IsNullOrWhiteSpace(options.Scope) ? GitHubDeviceAuthOptions.DEFAULT_SCOPE : options.Scope.Trim();
        var baseAddress = options.OAuthBaseUri.AbsoluteUri;
        _oauthBaseUri = baseAddress.EndsWith('/', StringComparison.Ordinal)
            ? options.OAuthBaseUri
            : new Uri(baseAddress + "/", UriKind.Absolute);
        _time = time;
        _httpHandler = new()
        {
            CheckCertificateRevocationList = true,
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        _httpClient = new(_httpHandler, false) { Timeout = effectiveProvider.GitHubApiTimeout, };
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DevAgents", "0.1.0"));
    }

    public bool IsConfigured
    {
        get
        {
            return !string.IsNullOrWhiteSpace(_clientId);
        }
    }

    public async Task<HostCredential> SignInAsync(IProgress<GitHubDeviceSignInChallenge> challenge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        if (!IsConfigured)
        {
            throw new InvalidOperationException("GitHub browser sign-in is not configured.");
        }

        var code = await RequestDeviceCodeAsync(cancellationToken).ConfigureAwait(false);
        var expiresAt = _time.GetUtcNow().AddSeconds(code.ExpiresIn);
        var intervalSeconds = code.Interval > 0 ? code.Interval : 5;
        challenge.Report(new GitHubDeviceSignInChallenge(code.UserCode, code.VerificationUri, expiresAt));

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = expiresAt - _time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                throw new InvalidOperationException("GitHub sign-in code expired. Start sign-in again.");
            }

            var delay = TimeSpan.FromSeconds(intervalSeconds);
            var wait = delay <= remaining ? delay : remaining;
            await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
            if (_time.GetUtcNow() >= expiresAt)
            {
                throw new InvalidOperationException("GitHub sign-in code expired. Start sign-in again.");
            }

            var token = await PollAccessTokenAsync(code.DeviceCode, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(token.AccessToken)
                && string.Equals(token.TokenType, "bearer", StringComparison.OrdinalIgnoreCase))
            {
                return CreateCredential(token);
            }

            switch (token.Error)
            {
                case "authorization_pending":
                    continue;

                case "slow_down":
                    intervalSeconds = token.Interval is > 0
                        ? Math.Max(token.Interval.Value, intervalSeconds + 5)
                        : intervalSeconds + 5;
                    continue;

                case "expired_token":
                    throw new InvalidOperationException("GitHub sign-in code expired. Start sign-in again.");

                case "access_denied":
                    throw new InvalidOperationException("GitHub sign-in was canceled or denied in the browser.");

                case "incorrect_client_credentials":
                case "device_flow_disabled":
                    throw new InvalidOperationException("GitHub OAuth app is not enabled for device sign-in.");

                default:
                    throw new InvalidOperationException("GitHub browser sign-in failed. Try again.");
            }
        }
    }

    public async Task<HostCredential?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        if (!IsConfigured)
        {
            return null;
        }

        var (succeeded, payload) = await PostFormAsync("login/oauth/access_token",
            [
                new("client_id", _clientId!),
                new("grant_type", "refresh_token"),
                new("refresh_token", refreshToken),
            ], GitHubDeviceAuthJsonContext.Default.GitHubAccessTokenPayload,
            "GitHub could not renew the account authorization. Try again.",
            "GitHub authorization renewal timed out. Try again.", cancellationToken).ConfigureAwait(false);
        if (payload?.Error is "bad_refresh_token" or "expired_token" or "incorrect_client_credentials")
        {
            return null;
        }

        if (!succeeded || string.IsNullOrWhiteSpace(payload?.AccessToken)
            || !string.Equals(payload.TokenType, "bearer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("GitHub could not renew the account authorization. Try again.");
        }

        return CreateCredential(payload);
    }

    private HostCredential CreateCredential(GitHubAccessTokenPayload payload)
    {
        var now = _time.GetUtcNow();
        return new(payload.AccessToken!, false)
        {
            RefreshToken = payload.RefreshToken,
            ExpiresAt = payload.ExpiresIn is > 0 ? now.AddSeconds(payload.ExpiresIn.Value) : null,
            RefreshExpiresAt = payload.RefreshTokenExpiresIn is > 0 ? now.AddSeconds(payload.RefreshTokenExpiresIn.Value) : null,
        };
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _httpHandler.Dispose();
    }

    private async Task<ValidatedDeviceCode> RequestDeviceCodeAsync(CancellationToken cancellationToken)
    {
        var (succeeded, payload) = await PostFormAsync(
            "login/device/code",
            [
                new KeyValuePair<string, string>("client_id", _clientId!),
                new KeyValuePair<string, string>("scope", _scope),
            ],
            GitHubDeviceAuthJsonContext.Default.GitHubDeviceCodePayload,
            "GitHub could not start browser sign-in. Try again.",
            "GitHub sign-in timed out while starting. Try again.",
            cancellationToken).ConfigureAwait(false);

        if (!succeeded || !string.IsNullOrWhiteSpace(payload?.Error))
        {
            if (payload?.Error is "device_flow_disabled" or "incorrect_client_credentials")
            {
                throw new InvalidOperationException("GitHub OAuth app is not enabled for device sign-in.");
            }

            throw new InvalidOperationException("GitHub could not start browser sign-in. Try again.");
        }

        if (string.IsNullOrWhiteSpace(payload?.DeviceCode) || string.IsNullOrWhiteSpace(payload.UserCode)
            || payload.ExpiresIn <= 0
            || !Uri.TryCreate(payload.VerificationUri, UriKind.Absolute, out var verificationUri)
            || !string.Equals(verificationUri.Scheme, _oauthBaseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(verificationUri.Host, _oauthBaseUri.Host, StringComparison.OrdinalIgnoreCase)
            || verificationUri.Port != _oauthBaseUri.Port || !string.IsNullOrEmpty(verificationUri.UserInfo))
        {
            throw new InvalidOperationException("GitHub returned an invalid browser sign-in response.");
        }

        return new ValidatedDeviceCode(payload.DeviceCode, payload.UserCode, verificationUri, payload.ExpiresIn, payload.Interval);
    }

    private async Task<GitHubAccessTokenPayload> PollAccessTokenAsync(string deviceCode, CancellationToken cancellationToken)
    {
        var (succeeded, payload) = await PostFormAsync(
            "login/oauth/access_token",
            [
                new KeyValuePair<string, string>("client_id", _clientId!),
                new KeyValuePair<string, string>("device_code", deviceCode),
                new KeyValuePair<string, string>("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
            ],
            GitHubDeviceAuthJsonContext.Default.GitHubAccessTokenPayload,
            "GitHub browser sign-in failed. Try again.",
            "GitHub browser sign-in timed out while waiting for confirmation.",
            cancellationToken).ConfigureAwait(false);

        if (payload is null || (!succeeded && !string.IsNullOrWhiteSpace(payload.AccessToken))
            || (succeeded && string.IsNullOrWhiteSpace(payload.AccessToken) && string.IsNullOrWhiteSpace(payload.Error)))
        {
            throw new InvalidOperationException("GitHub browser sign-in failed. Try again.");
        }

        return payload;
    }

    private async Task<(bool Succeeded, T? Payload)> PostFormAsync<T>(string relativePath,
        KeyValuePair<string, string>[] form, JsonTypeInfo<T> typeInfo, string failureMessage,
        string timeoutMessage, CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(form);
        try
        {
            using var response = await _httpClient.PostAsync(new Uri(_oauthBaseUri, relativePath), content, cancellationToken)
                .ConfigureAwait(false);
            var payload = await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);
            return (response.IsSuccessStatusCode, payload);
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException(failureMessage);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(timeoutMessage);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(failureMessage);
        }
    }

    private sealed record ValidatedDeviceCode(string DeviceCode, string UserCode, Uri VerificationUri, int ExpiresIn, int Interval);
}