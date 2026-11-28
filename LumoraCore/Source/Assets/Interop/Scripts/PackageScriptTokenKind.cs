// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

public enum PackageScriptTokenKind : byte
{
    End,
    Word,
    Integer,
    Real,
    Char,
    String,

    // $"..." with its holes still as text, the parser reads each hole on its own
    Interpolated,
    Symbol
}
