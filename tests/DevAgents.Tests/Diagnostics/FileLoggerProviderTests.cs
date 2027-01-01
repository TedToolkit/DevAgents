// -----------------------------------------------------------------------
// <copyright file="FileLoggerProviderTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.Logging;

namespace DevAgents.Tests;

internal sealed partial class FileLoggerProviderTests
{
    [Test]
    public async Task BeginScopeRendersInlineContextAndRedactsSecretsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-filelog-{Guid.NewGuid():N}");
        try
        {
            using var provider = new FileLoggerProvider(root);
            var logger = provider.CreateLogger("DevAgents.Tests.Logger");
            using (logger.BeginScope("Task:&5"))
            using (logger.BeginScope("Stage:Planning"))
            {
                LogSecretMessage(logger, "secret-token-value-123");
            }

            var logFile = Directory.GetFiles(root, "devagents-*.log").Single();
            var content = await File.ReadAllTextAsync(logFile).ConfigureAwait(false);

            await Assert.That(content).Contains("[Task:&5 | Stage:Planning]");
            await Assert.That(content).DoesNotContain("secret-token-value-123");
            await Assert.That(content).Contains("[REDACTED]");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Connecting with Bearer {Token}")]
    private static partial void LogSecretMessage(ILogger logger, string token);
}