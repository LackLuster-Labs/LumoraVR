// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public enum PackageProgramValueKind : byte
{
    Null,
    Bool,
    Integer,
    Float,
    Double,
    String,
    Type,
    Self,
    Array,
    Lanes,
    Struct,
    Unknown
}
