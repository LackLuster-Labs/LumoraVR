// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a renderer keeps its materials in a list, one place per part of its mesh, so no reference field by name reaches
// them. this hands one place over as a reference, Reference Target and Set Reference Target do the rest -xlinka
[Node("Assets/Materials/Renderer Material", Capability.WorldRead, Description = "Where a slot's renderer keeps the material for one part of its mesh, as a reference: Reference Target reads the material, Set Reference Target puts another in. Count is how many it holds.",
    Keywords = "mesh renderer material, material slot, shared material, set material, swap material")]
public sealed class RendererMaterial : ReadNode
{
    [return: Port("reference")]
    public static ISyncRef? Run(ScriptContext ctx, Slot? renderer, out int count, int index = 0)
    {
        count = 0;
        if (!ScriptReads.Visible(ctx, renderer) || renderer!.GetComponent<MeshRenderer>() is not { IsDestroyed: false } draw)
            return null;
        count = draw.Materials.Count;
        return index >= 0 && index < count ? draw.Materials.GetElement(index) : null;
    }
}
