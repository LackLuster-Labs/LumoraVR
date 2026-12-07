// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// a dark shell a little bigger than the part, only its inside faces draw so it reads as an edge round the tool. a light
// tool on a bright sky vanished without it, the bright body still carries it on a dark one - xlinka
internal static class ToolOutline
{
    private const string Name = "Outline";
    private const float Grow = 1.3f;
    private static readonly colorHDR Edge = new(0.035f, 0.04f, 0.055f, 1f);

    internal static void Ensure(Slot part, MeshRenderer source)
    {
        if (part == null || part.IsDestroyed || source == null || source.IsDestroyed)
            return;
        var shell = part.FindChild(Name, recursive: false) ?? part.AddSlot(Name);
        shell.LocalPosition.Value = float3.Zero;
        shell.LocalRotation.Value = floatQ.Identity;
        shell.LocalScale.Value = float3.One * Grow;

        var material = shell.GetComponent<UnlitMaterial>() ?? shell.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = Edge;
        material.UseVertexColor.Value = false;
        material.Culling.Value = Culling.Front;

        var renderer = shell.GetComponent<MeshRenderer>() ?? shell.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = source.Mesh.Target;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }
}
