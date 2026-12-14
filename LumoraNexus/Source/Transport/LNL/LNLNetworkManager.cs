// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Transport.LNL;

public sealed class LNLNetworkManager : INetworkManager
{
    public const string SCHEME = "lnl";
    // lnl-nat://<node address>:<port>/<sessionId> = punch through the hosts NAT node, relay through the same node if
    // the punch fails
    public const string NAT_SCHEME = "lnl-nat";
    // fragment tags on an lnl-nat address, punch and give up or relay without punching again
    public const string PunchOnlyTag = "punch";
    public const string RelayOnlyTag = "relay";

    private readonly LNLManager _inner = new();
    private readonly List<IListener> _listeners = new();
    private bool _disposed;

    // direct UDP at neutral priority. Steam relay can go higher, loopback transports lower -xlinka
    public int Priority => 0;

    public bool UsesPort => true;

    public IConnection CreateConnection(Uri uri)
    {
        if (uri == null) throw new ArgumentNullException(nameof(uri));
        return _inner.CreateConnection(uri);
    }

    public IListener CreateListener(ushort port, string sessionId)
    {
        var listener = new LNLListener(LNLManager.APP_ID, port, IPAddress.Any, sessionId);
        if (listener.IsInitialized)
        {
            _listeners.Add(listener);
            LumoraLogger.Debug($"[lnl] LNLNetworkManager: listener up on 0.0.0.0:{port}");
        }
        else
        {
            LumoraLogger.Error($"[lnl] LNLNetworkManager: failed to start listener on port {port}");
        }
        return listener;
    }

    public void GetSupportedSchemes(List<string> schemes)
    {
        if (schemes == null) return;
        schemes.Add(SCHEME);
        schemes.Add(NAT_SCHEME);
    }

    public bool SupportsScheme(string scheme)
        => string.Equals(scheme, SCHEME, StringComparison.OrdinalIgnoreCase)
           || string.Equals(scheme, NAT_SCHEME, StringComparison.OrdinalIgnoreCase);

    public List<Uri> GetPrioritizedUriList(IEnumerable<Uri> uris, out string expectedSessionId)
    {
        var result = new List<Uri>();
        expectedSessionId = null!;
        if (uris == null) return result;
        foreach (var uri in uris)
        {
            if (uri == null || !SupportsScheme(uri.Scheme))
                continue;
            result.Add(uri);
            if (expectedSessionId == null && string.Equals(uri.Scheme, NAT_SCHEME, StringComparison.OrdinalIgnoreCase))
                expectedSessionId = uri.AbsolutePath.Trim('/');
        }
        return result;
    }

    public void Update()
    {
        // inner PollEvents only drives its own CreateConnection links, listeners are owned here so poll them directly -xlinka
        _inner.PollEvents();
        for (int i = 0; i < _listeners.Count; i++)
        {
            if (_listeners[i] is LNLListener lnl) lnl.Poll();
        }
    }

    public void Stop()
    {
        if (_disposed) return;
        _inner.Stop();
        foreach (var listener in _listeners) listener.Close();
        _listeners.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }
}
