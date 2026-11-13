// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// action node, so every later node reading its dictionary gets this same instance
[Node("Data/Dictionaries/New Dictionary", Description = "An empty dictionary.",
    Keywords = "create map, hashmap, lookup table, map, key value")]
public sealed class NewDictionary<TKey, TValue> : ActionNode where TKey : notnull
{
    [return: Port("dictionary")]
    public static ScriptDictionary<TKey, TValue> Run(ScriptContextBase ctx) => new(ctx.Collections);
}
