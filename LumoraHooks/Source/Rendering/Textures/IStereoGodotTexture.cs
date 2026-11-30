// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// GodotTexture2D stays the left eye, the only eye on a flat screen. a VIEW_INDEX-aware shader samples this one too -xlinka
public interface IStereoGodotTexture : IGodotTexture
{
    Texture2D? RightEyeTexture2D { get; }
}
