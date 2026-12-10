// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Flow/Functions/Return", Description = "Ends a Function's body, handing back what is wired into it. \"fn\" names the Function it returns from, and its inputs are what that Function gives. Drop a value's wire on this title to give the Function another output of that type.")]
public sealed class Return : ScriptNode
{
}
