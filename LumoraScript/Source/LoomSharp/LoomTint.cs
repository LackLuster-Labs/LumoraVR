// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// Name marks a declaration after as, let, var, chain or func. - xlinka
public enum LoomTint : byte
{
    Plain,
    Keyword,
    Literal,
    Type,
    Call,
    Name,
    String,
    Number,
    Comment,
    Ref,
    Punctuation,
    Table
}
