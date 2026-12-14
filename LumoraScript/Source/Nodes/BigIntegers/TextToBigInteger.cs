// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// decimal with optional sign or hex after 0x, surrounding spaces and _ between digits allowed
// parsed false and value 0 when it's not a number or too long to hold
[Node("Math/Big Integers/Text To Big Integer", Description = "Reads a large integer from decimal or hexadecimal text. Reports whether parsing succeeded.",
    Keywords = "bignum, arbitrary precision, large number")]
public sealed class TextToBigInteger : ValueNode
{
    [return: Port("value")]
    public static ScriptBigInt Run(string? text, out bool parsed)
    {
        parsed = ScriptBigInt.TryParse(text, out var number);
        return number;
    }
}
