// -----------------------------------------------------------------------
// <copyright file="ReadRetry.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

/// <summary>Only for idempotent provider reads. Never wrap an agent run, a publication or an admission.</summary>
internal static class ReadRetry
{
    internal static async Task<T> ExecuteAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken,
        Action? beforeDelay = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await read().ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt < 2 && !cancellationToken.IsCancellationRequested && IsTransient(exception))
            {
                var delay = TimeSpan.FromMilliseconds(250 << attempt);
                if (exception is ProviderReadException { RetryAt: { } retryAt, })
                {
                    var requested = retryAt - DateTimeOffset.UtcNow;
                    if (requested > TimeSpan.FromSeconds(30))
                    {
                        throw;
                    }

                    if (requested > delay)
                    {
                        delay = requested;
                    }
                }

                beforeDelay?.Invoke();
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static bool IsTransient(Exception exception)
    {
        return exception switch
        {
            ProviderReadException provider => provider.Transient && !provider.AuthorityInvalid,
            HttpRequestException http => http.StatusCode is null || (int)http.StatusCode is 408 or 429 or >= 500 and <= 599,
            TimeoutException or TaskCanceledException => true,
            _ => false,
        };
    }
}