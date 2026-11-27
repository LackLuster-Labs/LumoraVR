// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Components;

// needs a build with the renderers occlusion culling on in the project settings and a mostly-walls world
// measured, draws halved but nothing back on a desktop and 0.45 ms a frame on a four-thread machine -xlinka
[ComponentCategory("Rendering")]
public class StaticOccluders : ImplementableComponent
{
    // metres, a surface counts once its largest side reaches this
    [Range(0.5f, 20f, "0.0")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinimumSize;

    // a mesh with more than this many triangles is left out
    public readonly Sync<int> MaximumTriangles;

    // the hook is the only listener
    public event System.Action? Invalidated;

    private bool _watching;

    public StaticOccluders()
    {
        MinimumSize = new Sync<float>(this, 2.5f);
        MaximumTriangles = new Sync<int>(this, 20000);
    }

    public override void OnStart()
    {
        base.OnStart();
        if (Slot != null)
        {
            Slot.SubtreeStructureChanged += OnStructureChanged;
            _watching = true;
        }
    }

    public override void OnDestroy()
    {
        if (_watching && Slot != null)
            Slot.SubtreeStructureChanged -= OnStructureChanged;
        _watching = false;
        base.OnDestroy();
    }

    private void OnStructureChanged(Slot changed) => Invalidated?.Invoke();
}
