// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Godot.Hooks;

// Whole = drawn somewhere the sweep cant place against a view, like an overlays own camera or split UI instances, so
// every picture on it keeps its whole chain
internal enum TextureStreamShow
{
    Hidden,
    Shown,
    Whole,
}
