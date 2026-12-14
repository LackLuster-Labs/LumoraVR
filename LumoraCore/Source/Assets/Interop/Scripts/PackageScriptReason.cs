// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public enum PackageScriptReason : byte
{
    None,
    NoNode,
    OtherBehaviour,
    EventByName,
    NetworkEvent,
    Ownership,
    Sync,
    Player,
    Delayed,
    Language,
    Unknown
}
