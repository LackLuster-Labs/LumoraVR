// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

public enum LoomLiteralKind : byte
{
    Null,
    Bool,
    Number,
    String,
    Numbers,

    // ref(n), a binding slot with no ref line
    Binding
}
