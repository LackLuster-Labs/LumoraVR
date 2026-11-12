// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public enum ScriptTypeKind : byte
{
    Bool,
    Int,
    Long,
    Float,
    Double,

    // one lane per number in declaration order, nested structs flattened, so float3, floatQ, color, int2, bool4, a
    // matrix by columns, a box by corners
    Vector,

    // opaque to scripts, an index into the instance's handle table. strings, slots, users, lists and fields all
    // travel this way -xlinka
    Handle,

    // lanes stated by a codec, narrower than its lane like byte or char, opaque bits like date, span or guid, a
    // quantity with units, or an enum name
    Coded
}
