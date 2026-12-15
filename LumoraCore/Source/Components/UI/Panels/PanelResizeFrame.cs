// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// Keep the last complete canvas under the pointer. Only the outline follows the drag.
internal sealed class PanelResizeFrame
{
    private Slot? _frame;
    private readonly Slot[] _edges = new Slot[4];

    public void Show(Slot panel, float2 start, float2 size, float2 sides, float units = 1f)
    {
        if (_frame == null || _frame.IsDestroyed)
        {
            if (start == size)
                return;
            _frame = panel.AddLocalSlot("Resize outline");
            var mesh = _frame.AttachComponent<BoxMesh>();
            var material = _frame.AttachComponent<UnlitMaterial>();
            material.BaseColor.Value = DashTheme.MeshTint(DashTheme.Accent);
            for (int i = 0; i < _edges.Length; i++)
            {
                var edge = _edges[i] = _frame.AddLocalSlot("Edge");
                var renderer = edge.AttachComponent<MeshRenderer>();
                renderer.Mesh.Target = mesh;
                renderer.Material.Target = material;
                renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            }
        }
        var center = (size - start) * sides * 0.5f;
        _frame.LocalPosition.Value = new float3(center.x, center.y, 3f) * units;
        for (int i = 0; i < 4; i++)
        {
            float side = (i & 1) == 0 ? -0.5f : 0.5f;
            var edge = _edges[i];
            edge.LocalPosition.Value = (i < 2 ? new float3(0, side * size.y, 0) : new float3(side * size.x, 0, 0)) * units;
            edge.LocalScale.Value = (i < 2 ? new float3(size.x + 4, 4, 1) : new float3(4, size.y, 1)) * units;
        }
    }

    public void Clear()
    {
        if (_frame is { IsDestroyed: false })
            _frame.Destroy();
        _frame = null;
        System.Array.Clear(_edges);
    }
}
