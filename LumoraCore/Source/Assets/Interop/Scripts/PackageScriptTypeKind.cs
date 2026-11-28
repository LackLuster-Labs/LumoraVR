// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public enum PackageScriptTypeKind : byte
{
    Unknown,
    Void,
    Null,
    Bool,
    Int,
    Float,
    Double,
    Long,
    String,
    Char,
    Object,

    // an engine type from the table: a vector, a slot, a user, a component on a slot
    Api,

    // a script enum or one from the table, an int either way
    Enum,

    // another script class, held as the slot it sits on
    Behaviour,
    Array,

    // keys to values, both of one type each
    Dictionary,

    // a type name used as the left of a static member, not a value
    Static
}
