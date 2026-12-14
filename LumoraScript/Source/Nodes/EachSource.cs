// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// the host lists the items. overlap sources are searched once with the node's query floats, the loop walks the result
public enum EachSource : byte
{
    Users,
    Children,
    OverlapSphere,
    OverlapBox
}
