// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Variables/Decrement Value", Description = "Takes \"by\", one unless set, from a Stored Value or a Local Value and writes it back, like Increment Value; whole numbers wrap below their smallest value.",
    Keywords = "subtract one, minus minus, decrease, count down")]
public sealed class DecrementValue<T> : ScriptNode
{
    public static bool IsValidGenericType => NodeRegistry.IsSteppable(typeof(T));
}
