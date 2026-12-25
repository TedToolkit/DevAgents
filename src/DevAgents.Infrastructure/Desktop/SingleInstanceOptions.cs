// -----------------------------------------------------------------------
// <copyright file="SingleInstanceOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Desktop;

public sealed record SingleInstanceOptions(
    string StateDirectory,
    string InstanceKey = "DevAgents.Desktop",
    TimeSpan? AcquireRetryWindow = null,
    TimeSpan? ActivationTimeout = null)
{
    public TimeSpan EffectiveAcquireRetryWindow
    {
        get
        {
            return AcquireRetryWindow ?? TimeSpan.FromSeconds(2);
        }
    }

    public TimeSpan EffectiveActivationTimeout
    {
        get
        {
            return ActivationTimeout ?? TimeSpan.FromSeconds(1.5);
        }
    }
}