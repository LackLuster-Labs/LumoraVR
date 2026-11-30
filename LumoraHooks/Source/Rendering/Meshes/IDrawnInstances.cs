// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// every instance a renderer draws through, one or one a surface, see ViewLatch -xlinka
internal interface IDrawnInstances
{
    void CollectDrawn(List<MeshInstance3D> into);
}
