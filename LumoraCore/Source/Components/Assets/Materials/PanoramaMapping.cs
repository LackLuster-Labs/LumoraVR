// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// lookup direction, View and WorldspaceView = surface to eye in object and world space, Normal = surface normal
// Perspective = pinhole camera across the mesh UVs
public enum PanoramaMapping
{
    View,
    WorldspaceView,
    Normal,
    Perspective
}
