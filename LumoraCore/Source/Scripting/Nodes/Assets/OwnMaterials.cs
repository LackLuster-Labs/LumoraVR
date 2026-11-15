// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// keep materials already on the renderer slot so repeated calls reuse the same owned copies - xlinka
[Node("Assets/Materials/Own Materials", Capability.WorldStructure, Description = "The materials a slot's renderer draws with, made its own: each one it shares is copied onto the slot and the renderer pointed at the copy, so changing it changes this object alone. Run again it gives the same copies.",
    Keywords = "unique material, material copy, per object material, instance material, renderer materials")]
public sealed class OwnMaterials : ActionNode
{
    [return: Port("first")]
    public static IAssetProvider<MaterialAsset>? Run(ScriptContext ctx, Slot? renderer, out ScriptList<IAssetProvider<MaterialAsset>> all)
    {
        all = new ScriptList<IAssetProvider<MaterialAsset>>(ctx.Collections);
        if (!ScriptReads.Reached(ctx, renderer, "renderer"))
            return null;
        if (renderer.GetComponent<MeshRenderer>() is not { IsDestroyed: false } draw)
        {
            ctx.Fail($"{ScriptReads.Named(renderer)} draws nothing");
            return null;
        }
        IAssetProvider<MaterialAsset>? first = null;
        Dictionary<Component, IAssetProvider<MaterialAsset>>? copies = null;
        for (int i = 0; i < draw.Materials.Count; i++)
        {
            var place = draw.Materials.GetElement(i);
            var material = place.Target;
            if (material is Component { IsDestroyed: false } shared && !ReferenceEquals(shared.Slot, renderer))
            {
                copies ??= new Dictionary<Component, IAssetProvider<MaterialAsset>>();
                if (!copies.TryGetValue(shared, out var copy))
                {
                    ScriptAttach.CheckPlace(ctx, renderer);
                    ScriptWrites.Check(ctx, place);
                    if (renderer.CopyComponent(shared) is not IAssetProvider<MaterialAsset> made)
                    {
                        ctx.Fail("the material was not copied");
                        return first;
                    }
                    copy = made;
                    copies[shared] = copy;
                }
                ScriptWrites.WriteReference(ctx, place, copy);
                material = copy;
            }
            if (material == null)
                continue;
            all.Add(material);
            first ??= material;
        }
        return first;
    }
}
