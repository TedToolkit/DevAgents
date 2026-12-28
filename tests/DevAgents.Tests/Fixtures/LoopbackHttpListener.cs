// -----------------------------------------------------------------------
// <copyright file="LoopbackHttpListener.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;

namespace DevAgents.Tests;

internal static class LoopbackHttpListener
{
    public static HttpListener Start(out Uri address, bool includeLocalhost = false)
    {
        // The OS can reassign the port between releasing the probe and starting the HTTP listener.
        for (var attempt = 1; ; attempt++)
        {
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            address = new($"http://127.0.0.1:{port}/");
            var listener = new HttpListener();
            listener.Prefixes.Add(address.AbsoluteUri);
            if (includeLocalhost)
            {
                listener.Prefixes.Add($"http://localhost:{port}/");
            }

            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException)
            {
                listener.Close();
                if (attempt >= 5)
                {
                    throw;
                }
            }
        }
    }
}