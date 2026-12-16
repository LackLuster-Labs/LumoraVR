// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// a Function by name as a value, for Call Function Value or a function's own input typed function. nothing is looked
// up here, the call finds it and checks its ports - xlinka
[Node("Flow/Functions/Function Value", Capability.Core,
    Description = "A function as a value: the Function called name on the script at target, or on this script when target is unwired. Pick it on the card, or press choose... on whatever takes a function and one of these is made for you. Hand it to Call Function Value or a list node like Map List, keep it in a variable, or pass it into another function with an input typed function. Empty name gives no value.",
    Keywords = "function reference, delegate, callback, higher order function, pass a function, function as value, lambda")]
public sealed class FunctionValue : ReadNode
{
    [return: Port("function")]
    public static ScriptFunctionRef? Run(ScriptContext ctx, string? name = "", [TellsUnwired] Slot? target = null)
    {
        var home = ctx.IsUnwired("target") ? ctx.Self : target;
        if (string.IsNullOrWhiteSpace(name) || home is not { IsDestroyed: false })
            return null;
        return new ScriptFunctionRef(home, name.Trim());
    }
}
