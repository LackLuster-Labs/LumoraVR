// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a collider a local volume is measured against, in its object's own space and our handedness. Size is the box, Radius
// and Height the sphere or capsule, Axis the capsule's (0 x, 1 y, 2 z). a mesh has no size here, its bounds come with
// the stored collider mesh
internal readonly record struct UnityPostShape(UnityPostShapeKind Kind, float3 Center, float3 Size, float Radius, float Height, int Axis);
