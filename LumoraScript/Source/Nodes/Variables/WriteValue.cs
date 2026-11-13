// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// "var" names the StoredValue node it writes
[Node("Variables/Write Value", Description = "Writes a Stored Value or a Local Value. Make one from the card's button, or drag the yellow square onto one you have.",
    Keywords = "set variable, assign, store, write variable")]
public sealed class WriteValue<T> : ScriptNode
{
}
