// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Worlds/This World", Capability.WorldRead, Description = "The world these nodes are in, to compare with Focused World or pick out of Open Worlds.",
    Keywords = "current world, own world, self world, here")]
[Evaluates(Evaluation.Fixed)]
public sealed class ThisWorld : ReadNode
{
    [return: Port("world")]
    public static ScriptWorld? Run(ScriptContext ctx) => ScriptWorld.Of(ctx.World);
}
