// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// only the picked one is worked out. for two values by true or false use Conditional
[Picks(Grows = VariadicAttribute.Limit)]
[Node("Logic/Select", Description = "One of its values by index, 0 first; any other index gives the type's empty value. Only the picked value is worked out. Add or remove values in the card's options.",
    Keywords = "multiplex, mux, switch, pick, choose, by index")]
public sealed class Select<T> : ValueNode
{
    public static T Run(int index, T a, T b, T c, T d) => index switch
    {
        0 => a,
        1 => b,
        2 => c,
        3 => d,
        _ => default!,
    };
}
