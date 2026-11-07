// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Transport;

// owned by an INetworkManager, polled through INetworkManager.Update
public interface IListener : IDisposable
{
    bool IsActive { get; }

    // null for relay-only transports, they only have a global URI
    Uri LocalUri { get; }

    // carries the session id so one hub can host several worlds
    Uri GlobalUri { get; }

    // fires on the network thread
    event Action<IConnection> PeerConnected;

    // close, timeout or transport error
    event Action<IConnection> PeerDisconnected;

    // stops accepting and drops every active peer
    void Close();
}
