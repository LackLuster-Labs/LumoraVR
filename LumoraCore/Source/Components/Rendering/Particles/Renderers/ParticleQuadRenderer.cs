// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// size is the full width and height, unlike the built-in draw whose 2 unit sphere makes every particle twice its size -xlinka
[ComponentCategory("Rendering/Particles/Renderers")]
public sealed class ParticleQuadRenderer : ParticleRendererBase
{
    [Group("Shape")]
    public readonly Sync<ParticleQuadAlignment> Alignment = new();

    // only without a texture
    public readonly Sync<ParticleQuadShape> Shape = new();

    // Axis and Flat
    public readonly Sync<float3> Axis = new();
    public readonly Sync<ParticleAxisSpace> AxisSpace = new();

    [Group("Stretch")]
    // Velocity only, length along the motion as a multiple of the particle height
    public readonly Sync<float> LengthScale = new();

    // Velocity only, seconds of travel added to the length. the particle keeps its front edge and the streak grows back
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SpeedStretch = new();

    [Group("Edges")]
    // fades where the quad meets geometry. on headsets and phones the frame copies its depth out while one is drawn
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SoftEdge = new();

    // fades the quad out over this distance from the eye, so a sprite never slaps you in the face
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> NearFade = new();

    public override void OnInit()
    {
        base.OnInit();
        Alignment.Value = ParticleQuadAlignment.FaceView;
        Shape.Value = ParticleQuadShape.SoftDot;
        Axis.Value = float3.Up;
        AxisSpace.Value = ParticleAxisSpace.World;
        LengthScale.Value = 1f;
        SpeedStretch.Value = 0.05f;
    }
}
