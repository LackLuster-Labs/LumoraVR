// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/Art-Net/On Diagnostic", Description = "A device sent a diagnostic to the sender bound as its source, which has to be polling with Ask For Diagnostics on. Below its Diagnostic Priority is ignored. 10 a second at most.",
    Keywords = "artnet, dmx, light, lighting, artdiagdata, diagnostics, log, report")]
[SourcedEvent("artNetSender")]
public sealed class OnArtNetDiagnostic : EventNode<ArtNetDiagnosticHeard>
{
    public static void Listen(EventHearing<ArtNetDiagnosticHeard> hearing)
    {
        if (hearing.Source is not ArtNetSender { IsDestroyed: false } sender)
            return;
        Action<string, int, int, string> heard = (text, priority, port, from) => hearing.Raise(new ArtNetDiagnosticHeard(text, priority, port, from));
        sender.DiagnosticHeard += heard;
        hearing.Until(() => sender.DiagnosticHeard -= heard);
    }
}
