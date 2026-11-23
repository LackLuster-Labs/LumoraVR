// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Touch;

// Distance is along the sources ray which starts behind the tip so depth reads straight off it
// Normal points at the readable side, a tip on that side is short of the face and past it is pressing
public readonly struct TouchSurfaceHit
{
    public readonly float Distance;
    public readonly float3 Point;
    public readonly float3 Normal;
    // surface coords, canvas units on a canvas and unrolled metres on the dash, passed back with the pointer update
    public readonly float2 Local;

    public TouchSurfaceHit(float distance, in float3 point, in float3 normal, in float2 local)
    {
        Distance = distance;
        Point = point;
        Normal = normal;
        Local = local;
    }
}

// pointer ids one per hand in the 900 band under UIInteractionSource.Touch so a laser never shares state with a poke
public interface ITouchSurface
{
    bool AcceptsPhysicalTouch { get; }

    // ray starts behind the tip and runs along the finger. false when it misses the face, hits from behind, or runs past rayLength
    bool TryTouchProject(in float3 rayOrigin, in float3 rayDirection, float rayLength, out TouchSurfaceHit hit);

    void UpdateTouchPointer(int pointerId, in TouchSurfaceHit hit, bool pressed, User? actor);

    void ClearTouchPointer(int pointerId, User? actor);
}
