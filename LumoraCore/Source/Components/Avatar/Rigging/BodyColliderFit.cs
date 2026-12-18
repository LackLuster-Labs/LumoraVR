// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// what a body collider was last fitted to. a collider that no longer matches was changed by hand and keeps its values
[ComponentCategory("Hidden")]
public sealed class BodyColliderFit : Component
{
    public readonly Sync<float> Radius = new();
    public readonly Sync<float> Height = new();
    public readonly Sync<float3> Position = new();
    public readonly Sync<floatQ> Rotation = new();
}
