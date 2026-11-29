// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Scripting;

// Along from the output end, Point in graph space, Distance along the ray, RayPoint where the ray passes nearest
public readonly record struct ScriptWireHit(ScriptWireKey Key, float Along, float3 Point, float Distance, float3 RayPoint);
