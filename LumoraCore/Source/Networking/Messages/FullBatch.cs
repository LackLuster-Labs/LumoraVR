// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Sync;

public class FullBatch : BinaryMessageBatch
{
    public override MessageType MessageType => MessageType.Full;
    public override bool Reliable => true;
    public bool UseBackgroundQueue { get; set; }
    public override bool Background => UseBackgroundQueue;

    // total records on every slice so joiner progress counts against the world not the first slice
    // zero on any other full batch -xlinka
    public int ExpectedRecords { get; set; }

    public FullBatch(ulong stateVersion, ulong syncTick, IConnection sender = null!)
        : base(stateVersion, syncTick, sender)
    {
    }
}
