// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Audio;
using Lumora.Core.Components;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop.Unity;

internal static class UnityWorldObjects
{
    public const int LightClass = 108;
    public const int BoxColliderClass = 65;
    public const int SphereColliderClass = 135;
    public const int CapsuleColliderClass = 136;
    public const int MeshColliderClass = 64;
    public const int ReflectionProbeClass = 215;
    public const int TerrainClass = 218;
    public const int TerrainColliderClass = 154;
    public const int MonoBehaviourClass = 114;
    public const int ParticleClass = 198;
    public const int ParticleForceFieldClass = 330;
    public const int AudioSourceClass = 82;
    public const int AudioLowPassClass = 169;
    public const int AnimatorClass = 95;
    public const int AnimationClass = 111;
    public const int RigidbodyClass = 54;

    private const int WalkthroughLayer = 17;
    private const float SceneryProbeSize = 200f;

    // a node stays if it or any child carries something
    public static void MarkKept(List<UnityWorldNode> roots)
    {
        foreach (var root in roots)
        {
            Mark(root);
            root.Keep = true;
        }
    }

    private static bool Mark(UnityWorldNode node)
    {
        if (node.Components != null && node.Components.Any(IsPickup))
            node.KeepTriggers = true;
        bool keep = (node.Renderer != null && node.Renderer.Mesh != null | node.Renderer.Added != null)
            || (node.Components != null && node.Components.Any(Carries)) || node.Scripted || node.InUi || node.HoldsProbes;
        foreach (var child in node.Children)
            keep |= Mark(child);
        node.Keep = keep;
        return keep;
    }

    private static bool Carries(UnityDocument d) => d.ClassId switch
    {
        LightClass or BoxColliderClass or SphereColliderClass or CapsuleColliderClass or MeshColliderClass or ReflectionProbeClass or TerrainClass
            or AudioSourceClass or AnimatorClass or ParticleClass or UnityWorldScriptedParts.TrailRendererClass => true,
        MonoBehaviourClass => IsDescriptor(d) || IsPickup(d) || IsMirror(d) || UnityWorldPost.Carries(d),
        _ => false,
    };

    public static bool Kept(UnityDocument d) => Carries(d) || d.ClassId is TerrainColliderClass or AnimatorClass or RigidbodyClass or AnimationClass
        or AudioLowPassClass || d.ClassId == MonoBehaviourClass && UnityAvatarBuilder.IsSpatialAudio(d) || UnityWorldUi.IsUi(d) || UnityWorldScriptedParts.Kept(d)
        || UnityWorldPost.IsVolume(d);

    public static void MarkMoved(IEnumerable<UnityWorldNode> nodes)
    {
        foreach (var node in nodes)
            if (node.Components != null && node.Components.Any(c => c.ClassId is AnimatorClass or AnimationClass or RigidbodyClass))
                Moved(node);
    }

    private static void Moved(UnityWorldNode node)
    {
        if (node.Moved)
            return;
        node.Moved = true;
        foreach (var child in node.Children)
            Moved(child);
    }

    // report name for what gets left behind
    public static string? InertName(UnityDocument d) => d.ClassId switch
    {
        ParticleForceFieldClass => "Particle force fields",
        MonoBehaviourClass => "Scripts",
        _ => null,
    };

    public static bool IsKinematic(UnityDocument d) => d.ClassId == RigidbodyClass && (d["m_IsKinematic"]?.Int() ?? 0) != 0;

    // a rigid body as the file has it, kinematic till a script lets it go
    public static void AddBody(UnityDocument d, Slot slot)
    {
        var body = slot.AttachComponent<RigidBody>();
        body.Mass.Value = MathF.Max(0.001f, d["m_Mass"]?.Float() ?? 1f);
        body.IsKinematic.Value = (d["m_IsKinematic"]?.Int() ?? 0) != 0;
        body.UseGravity.Value = (d["m_UseGravity"]?.Int(1) ?? 1) != 0;
        body.LinearDamping.Value = MathF.Max(0f, d["m_Drag"]?.Float() ?? 0f);
        body.AngularDamping.Value = MathF.Max(0f, d["m_AngularDrag"]?.Float() ?? 0.05f);
    }

    public static bool IsDescriptor(UnityDocument d) => d.ClassId == MonoBehaviourClass && d["spawns"] != null && d["RespawnHeightY"] != null;

    public static bool IsMirror(UnityDocument d) => d.ClassId == MonoBehaviourClass && d["m_ReflectLayers"] != null && d["m_DisablePixelLights"] != null;

    // a thing a hand picks up, told by the fields only it has
    public static bool IsPickup(UnityDocument d) => d.ClassId == MonoBehaviourClass && d["pickupable"] != null && d["AutoHold"] != null && d["proximity"] != null;

    // a pickup is a grabbable here: taken whole, never scaled, from another hand unless theft was off. its colliders
    // stay even when they are triggers, they are what a hand reaches for
    public static void AddPickup(UnityDocument d, Slot slot, UnityWorldStats stats)
    {
        var grab = slot.GetComponent<Grabbable>() ?? slot.AttachComponent<Grabbable>();
        grab.AllowGrab.Value = (d["pickupable"]?.Int(1) ?? 1) != 0;
        grab.Scalable.Value = false;
        grab.AllowSnatch.Value = (d["DisallowTheft"]?.Int() ?? 0) == 0;
        grab.ReturnToParent.Value = false;
        // a grab takes the pickup for the grabber, its scripts read that as its owner
        UnityWorldScriptedParts.SyncOn(slot);
        stats.Pickups++;
    }

    public static (PhosMesh Mesh, float Unit)? ColliderMesh(UnityWorldScene scene, UnityDocument d)
    {
        var mesh = d["m_Mesh"]?.Ref ?? default;
        if (mesh.Guid == null)
            return null;
        if (scene.Models.TryGetValue(mesh.Guid, out var model) && model != null && model.FindMesh(mesh.FileId) is { } found)
            return (found.Mesh.Mesh, model.Unit);
        return null;
    }

    public static bool IsDirectional(UnityDocument d) => (d["m_Type"]?.Int(2) ?? 2) == 1;

    // a sound source plays through its object's cue player and output, the spatial settings beside it read with it
    public static AudioCuePlayer AddSound(UnityWorldNode node, UnityDocument d, Slot slot, IAssetProvider<AudioClip>? clip, UnityWorldStats stats)
    {
        UnityDocument? spatial = null;
        foreach (var other in node.Components!)
        {
            if (other.ClassId == MonoBehaviourClass && UnityAvatarBuilder.IsSpatialAudio(other))
            {
                spatial = other;
                break;
            }
        }
        var cue = UnityAvatarBuilder.SoundOn(slot, d, spatial, clip);
        stats.Sounds++;
        return cue;
    }

    // a low pass filter on a source's object is a filter effect in its output, its cutoff the first key of the
    // file's curve, a fraction of the top frequency
    public static void AddLowPass(UnityDocument d, Slot slot)
    {
        if (slot.GetComponent<AudioOutput>() is not { } output)
            return;
        var filter = slot.AttachComponent<FilterEffect>();
        filter.Type.Value = BiquadFilterType.LowPass;
        float fraction = d["lowpassLevelCustomCurve"]?["m_Curve"] is UnitySeq { Items.Count: > 0 } keys ? keys.Items[0]["value"]?.Float(1f) ?? 1f : 1f;
        filter.Frequency.Value = System.Math.Clamp(fraction * BiquadSettings.MaxFrequency, BiquadSettings.MinFrequency, BiquadSettings.MaxFrequency);
        filter.Q.Value = System.Math.Clamp(d["m_LowpassResonanceQ"]?.Float(1f) ?? 1f, BiquadSettings.MinQ, BiquadSettings.MaxQ);
        filter.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        output.Effects.Add(filter);
    }

    public static Light? AddLight(UnityDocument d, Slot slot, UnityWorldStats stats)
    {
        int unityType = d["m_Type"]?.Int(2) ?? 2;
        if (unityType > 2)
        {
            stats.Inert["Area lights"] = stats.Inert.GetValueOrDefault("Area lights") + 1;
            return null;
        }
        var light = slot.AttachComponent<Light>();
        light.Type.Value = unityType switch { 0 => LightType.Spot, 1 => LightType.Directional, _ => LightType.Point };
        var c = d["m_Color"];
        light.LightColor.Value = new color(c?["r"]?.Float(1f) ?? 1f, c?["g"]?.Float(1f) ?? 1f, c?["b"]?.Float(1f) ?? 1f, 1f);
        light.Intensity.Value = d["m_Intensity"]?.Float(1f) ?? 1f;
        light.Range.Value = d["m_Range"]?.Float(10f) ?? 10f;
        light.SpotAngle.Value = d["m_SpotAngle"]?.Float(30f) ?? 30f;
        var shadows = d["m_Shadows"];
        int shadowType = shadows?["m_Type"]?.Int() ?? 0;
        light.Shadows.Value = shadowType switch { 0 => ShadowType.None, 1 => ShadowType.Hard, _ => ShadowType.Soft };
        light.ShadowStrength.Value = shadows?["m_Strength"]?.Float(1f) ?? 1f;
        light.Falloff.Value = LightFalloff.Inverse;
        // lights point along +Z in the file, -Z here
        light.RotationOffset.Value = floatQ.AxisAngle(float3.Up, MathF.PI);
        if (unityType == 1)
        {
            light.ShadowMaxDistance.Value = 120f;
            light.ShadowSplits.Value = ShadowSplitMode.Four;
        }
        else
        {
            light.ShadowFadeDistance.Value = 30f;
        }
        light.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        stats.Lights++;
        return light;
    }

    public static ReflectionProbe AddProbe(UnityDocument d, Slot slot, UnityWorldStats stats)
    {
        var probeSlot = slot.AddSlot("Reflection Probe");
        var offset = Mirror(d["m_BoxOffset"]);
        probeSlot.LocalPosition.Value = offset;
        var probe = probeSlot.AttachComponent<ReflectionProbe>();
        var size = d["m_BoxSize"];
        probe.Size.Value = new float3(size?["x"]?.Float(10f) ?? 10f, size?["y"]?.Float(10f) ?? 10f, size?["z"]?.Float(10f) ?? 10f);
        probe.OriginOffset.Value = -offset;
        probe.Intensity.Value = d["m_IntensityMultiplier"]?.Float(1f) ?? 1f;
        // picked per object in the project, per pixel here so a box hundreds of metres wide outlines itself like shit
        // on anything glossy. sky only across that distance
        float widest = MathF.Max(probe.Size.Value.x, MathF.Max(probe.Size.Value.y, probe.Size.Value.z));
        bool scenery = widest > SceneryProbeSize;
        probe.SkyOnly.Value = scenery;
        probe.BoxProjection.Value = !scenery && (d["m_BoxProjection"]?.Int() ?? 0) != 0;
        probe.BlendDistance.Value = d["m_BlendDistance"]?.Float(1f) ?? 1f;
        probe.AmbientMode.Value = ProbeAmbientMode.Disabled;
        probeSlot.ActiveSelf.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        stats.Probes++;
        return probe;
    }

    // shows the cubemap the probe was baked to, no capture of the rebuilt scene
    public static void ShowBaked(ReflectionProbe probe, Uri picture)
    {
        var cubemap = probe.Slot.AttachComponent<StaticCubemap>();
        cubemap.URL.Value = picture;
        UnityCubemapSource.Apply(cubemap, picture);
        probe.Cubemap.Target = cubemap;
        probe.UpdateMode.Value = ProbeUpdateMode.FromCubemap;
    }

    private static float3 Mirror(UnityNode? v) => v == null ? float3.Zero : new float3(-(v["x"]?.Float() ?? 0f), v["y"]?.Float() ?? 0f, v["z"]?.Float() ?? 0f);

    // true if a collider landed on the slot. a trigger only feeds scripts, so it stays only where a converted one
    // listens to it
    public static bool AddCollider(UnityDocument d, UnityWorldNode node, Slot slot, Func<Uri, float, MeshProvider> meshProvider, UnityWorldStats stats)
    {
        bool trigger = (d["m_IsTrigger"]?.Int() ?? 0) != 0;
        if ((d["m_Enabled"]?.Int(1) ?? 1) == 0 || (trigger && !node.KeepTriggers))
            return false;
        Collider? collider = null;
        switch (d.ClassId)
        {
            case BoxColliderClass:
                {
                    var box = slot.AttachComponent<BoxCollider>();
                    var size = d["m_Size"];
                    box.Size.Value = new float3(size?["x"]?.Float(1f) ?? 1f, size?["y"]?.Float(1f) ?? 1f, size?["z"]?.Float(1f) ?? 1f);
                    box.Offset.Value = Mirror(d["m_Center"]);
                    collider = box;
                    break;
                }
            case SphereColliderClass:
                {
                    var sphere = slot.AttachComponent<SphereCollider>();
                    sphere.Radius.Value = d["m_Radius"]?.Float(0.5f) ?? 0.5f;
                    sphere.Offset.Value = Mirror(d["m_Center"]);
                    collider = sphere;
                    break;
                }
            case CapsuleColliderClass:
                {
                    int axis = d["m_Direction"]?.Int(1) ?? 1;
                    var host = slot;
                    if (axis != 1)
                    {
                        host = slot.AddSlot("Capsule");
                        host.LocalRotation.Value = axis == 0 ? floatQ.AxisAngle(float3.Forward, MathF.PI * 0.5f) : floatQ.AxisAngle(float3.Right, MathF.PI * 0.5f);
                        host.LocalPosition.Value = Mirror(d["m_Center"]);
                    }
                    var capsule = host.AttachComponent<CapsuleCollider>();
                    capsule.Radius.Value = d["m_Radius"]?.Float(0.5f) ?? 0.5f;
                    capsule.Height.Value = d["m_Height"]?.Float(2f) ?? 2f;
                    if (axis == 1)
                        capsule.Offset.Value = Mirror(d["m_Center"]);
                    collider = capsule;
                    break;
                }
            case MeshColliderClass:
                {
                    if (node.ColliderMeshes == null || !node.ColliderMeshes.TryGetValue(d, out var shape))
                        return false;
                    var mesh = slot.AttachComponent<MeshCollider>();
                    mesh.Mesh.Target = meshProvider(shape.Uri, shape.Unit);
                    mesh.Convex.Value = (d["m_Convex"]?.Int() ?? 0) != 0;
                    collider = mesh;
                    break;
                }
        }
        if (collider == null)
            return false;
        PlaceOnRect(node, slot, collider);
        if (trigger)
        {
            collider.Type.Value = ColliderType.Trigger;
            collider.CharacterSolid.Value = false;
            stats.Colliders++;
            return true;
        }
        // door with nothing left to open it must not be a wall
        collider.CharacterSolid.Value = node.Layer != WalkthroughLayer && !node.Moved;
        stats.Colliders++;
        return true;
    }

    // a collider on an object under a canvas goes where the rects put the object. the slot itself stays, the canvas
    // lays out its rects and never reads it
    private static void PlaceOnRect(UnityWorldNode node, Slot slot, Collider collider)
    {
        if (UnityWorldUi.PlacedPivot(node) is not { } pivot)
            return;
        var shift = slot.GlobalPointToLocal(pivot);
        if (ReferenceEquals(collider.Slot, slot))
            collider.Offset.Value += shift;
        else if (collider.Slot is { } host && ReferenceEquals(host.Parent, slot))
            host.LocalPosition.Value += shift;
    }
}
