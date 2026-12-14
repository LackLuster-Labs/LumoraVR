// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Nexus.Transport;

public interface INetworkManager : IDisposable
{
    // higher wins when several managers share a URI scheme, lets a Steam relay outrank direct UDP
    int Priority { get; }

    // false for relay transports where the listener is a user ID, not a port
    bool UsesPort { get; }

    // caller wires the event handlers, then calls Connect
    IConnection CreateConnection(Uri uri);

    // port ignored when UsesPort is false. sessionId seeds the listener's GlobalUri
    IListener CreateListener(ushort port, string sessionId);

    // appends, doesn't clear the list
    void GetSupportedSchemes(List<string> schemes);

    bool SupportsScheme(string scheme);

    // filters and orders a listing's candidate URIs for this transport
    // expectedSessionId comes from the URI when there is one (relay transports embed it)
    List<Uri> GetPrioritizedUriList(IEnumerable<Uri> uris, out string expectedSessionId);

    // call every frame from the engine loop while any connection or listener is active
    void Update();

    void Stop();
}
