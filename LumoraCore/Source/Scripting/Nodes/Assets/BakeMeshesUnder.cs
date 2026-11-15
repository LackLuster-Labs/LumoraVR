// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Meshes/Bake Meshes", Capability.WorldStructure, Description = "Combines meshes under a slot into one mesh, keeping separate material parts. Reports the result when finished.",
    Keywords = "merge meshes, optimize, batch meshes")]
[Answers("baked", "failed")]
public sealed class BakeMeshesUnder : AwaitNode<MeshesBaked>
{
    public static void Start(ScriptContext ctx, AwaitTicket<MeshesBaked> ticket, Slot? root, bool hidden = false)
        => ScriptBake.Start(ctx, ticket, root, hidden);
}
