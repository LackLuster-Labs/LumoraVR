// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Networking;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Sync;

public class DeltaBatch : BinaryMessageBatch
{
    public override MessageType MessageType => MessageType.Delta;
    public override bool Reliable => true;

    // the host stamps one writer byte per batch instead of per value. Guests use it to identify writers;
    // RESERVED_BYTE means unknown - xlinka
    public byte WriterByte { get; set; } = RefIDConstants.RESERVED_BYTE;

    // wire, a batch the host applied over several frames goes out in parts, one per frame, between the hosts own
    // deltas
    // Whole, PartMore (more to come) or PartLast. receivers hold back what the parts trigger till the last one lands -xlinka
    public const byte Whole = 0;
    public const byte PartMore = 1;
    public const byte PartLast = 2;

    public byte Part { get; set; } = Whole;

    // HOST only, never on the wire. a removal this batch asked for that the host refused while the thing stays, with the
    // collection it was asked of. its sender took it out already and gets it back, see SessionSyncManager.ReturnKept - xlinka
    internal List<(SyncElement Collection, RefID Key)>? Kept { get; private set; }

    internal void NoteKept(SyncElement collection, RefID key)
    {
        Kept ??= new List<(SyncElement Collection, RefID Key)>();
        foreach (var kept in Kept)
        {
            if (kept.Key == key)
                return;
        }
        Kept.Add((collection, key));
    }

    public DeltaBatch(ulong stateVersion, ulong syncTick, IConnection sender = null!)
        : base(stateVersion, syncTick, sender)
    {
    }
}
