// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop;

// package mirrors come in as our planar view, the view only knows its plane. the glass they film for is the quad on
// their renderer, so it gets its size too and a mirror out of everyone's sight stops filming -xlinka
internal static class PackageMirrors
{
    public static void Finish(Slot root)
    {
        int sized = 0, following = 0;
        foreach (var view in root.GetComponentsInChildren<PlanarView>())
        {
            if (view is Mirror || view.SurfaceSize.Value != float2.Zero)
                continue;
            if (Glass(view) is not { } quad)
                continue;
            var size = quad.Size.Value;
            if (!float.IsFinite(size.x) || !float.IsFinite(size.y) || size.x <= 0f || size.y <= 0f)
                continue;
            // a quad sized by its rect follows the panel as it opens, the glass keeps up with it
            if (quad.Size.IsDriven)
            {
                var copy = view.Slot.AttachComponent<Components.Utility.CopyValue<float2>>();
                copy.Source.Target = quad.Size;
                copy.Target.DriveTarget(view.SurfaceSize);
                following++;
            }
            else
                view.SurfaceSize.Value = size;
            sized++;
        }
        if (sized > 0)
            Logger.Debug($"Package import: {sized} mirror view(s) took their glass from the quad they film for ({following} follow a panel)");
    }

    // the renderer's quad, only when the view sits on it or a child of it with the same plane, centre and scale, so the
    // quad's size is the glass in the view's own units
    private static QuadMesh? Glass(PlanarView view)
    {
        if (view.Renderer.Target is not { IsDestroyed: false } renderer || renderer.Mesh.Target is not QuadMesh quad
            || renderer.Slot is not { } surface || view.Slot is not { } at)
            return null;
        if (!ReferenceEquals(at, surface) && !at.IsDescendantOf(surface))
            return null;
        if (MathF.Abs(quad.Rotation.Value.w) < 0.9999f)
            return null;
        var size = quad.Size.Value;
        float reach = MathF.Max(MathF.Abs(size.x), MathF.Abs(size.y));
        var offset = surface.GlobalPointToLocal(at.GlobalPosition);
        if (offset.Length > reach * 0.01f)
            return null;
        var normal = surface.GlobalDirectionToLocal(at.LocalDirectionToGlobal(float3.Backward)).Normalized;
        if (MathF.Abs(normal.z) < 0.999f)
            return null;
        var across = surface.GlobalScale;
        var mine = at.GlobalScale;
        if (MathF.Abs(MathF.Abs(mine.x / across.x) - 1f) > 0.001f || MathF.Abs(MathF.Abs(mine.y / across.y) - 1f) > 0.001f)
            return null;
        return quad;
    }
}
