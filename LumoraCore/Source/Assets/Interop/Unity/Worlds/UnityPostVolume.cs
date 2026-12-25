// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// a post volume as the package stores it, read before the scene lets go of its files. Shapes are its object's
// enabled colliders, the distance a local volume blends over is measured to the nearest. SeenByCamera = its layer is
// one the world's view camera takes volumes from, the others never apply there. Look = the grade inside it at full
// influence, the global ones under it included. Carry = it gets a slot and components, LeftOut says why not
internal sealed class UnityPostVolume
{
    public UnityWorldNode Node = null!;
    public UnityDocument Doc = null!;
    public string ProfilePath = "";
    public bool VolumeProfile;
    public bool Global;
    public bool Enabled;
    public bool SeenByCamera;
    public int Layer;

    // as stored. the older format halves the distance before comparing, so its fade ends at twice this and falls off
    // with the square, 1 - (d/2)^2 / BlendDistance^2
    public float BlendDistance;
    public float Weight = 1f;
    public float Priority;
    public readonly List<UnityPostShape> Shapes = new();
    public readonly List<UnityPostEffect> Effects = new();
    public UnityPostLook? Look;
    public UnityPostBloom? Bloom;
    public UnityPostOcclusion? Occlusion;
    public UnityPostScreen? Screen;
    public bool Carry;
    public UnityPostLeftOut LeftOut;
    public Slot? Slot;
}
