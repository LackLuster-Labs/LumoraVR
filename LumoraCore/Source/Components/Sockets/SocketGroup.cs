// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Sockets;

// one switch for every socket that points here, and auto pick lets plugs use any socket marked for it while its own
// switch is off. the one a plug goes for only counts as active while its in use - xlinka
[ComponentCategory("Interaction/Touch")]
public sealed class SocketGroup : Component
{
    public readonly Sync<bool> On;
    public readonly Sync<bool> AutoPick;

    public SocketGroup()
    {
        On = new Sync<bool>(this, true);
        AutoPick = new Sync<bool>(this, false);
    }

    public bool AllowsSockets => Enabled.Value && On.Value && Slot is { IsDestroyed: false } slot && slot.IsActive;

    public bool Picks => AllowsSockets && AutoPick.Value;
}
