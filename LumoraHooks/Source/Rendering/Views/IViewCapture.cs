// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// a view drawn into a texture this frame like a mirror or portal capture or a filming camera, as a watcher of what it
// films
// Depth = how many such views sit between it and an eye, 0 when an eye looks at it directly
internal interface IViewCapture
{
    int Depth { get; }

    // share of this views height a sphere on these layers covers, 0 when it doesnt draw it. asker is the texture
    // doing the query and never counts as a watcher of itself
    float Share(in Vector3 centre, float radius, uint layers, object? asker);

    // pixels the whole glass spans in this view, centred on glass with size along its x and y, measured the way
    // MirrorCaptureMath.GlassPixels does so a capture of all of it is sized for this view too. 0 when it doesnt draw it
    float GlassPixels(in Transform3D glass, Vector2 size, uint layers, object? asker) => 0f;

    // what it films from this frame for texture streaming, one view per camera drawing now
    void AddStreamViews(List<TextureStreamView> into)
    {
    }
}
