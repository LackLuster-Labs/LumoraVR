// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Assets.Interop.Unity;

// missing particle materials use the soft default dot
// successfully converted shaders keep their own rendering - xlinka
internal static class UnityWorldParticleLook
{
    public sealed record Sources(
        Func<string?, MaterialProvider?> Material,
        Func<string, (UnityMaterialData Data, UnityShaderFamily Family, string? Shader)?> Data,
        Func<string, long, string, IWorldElement?> Asset);

    private const string BuiltinExtra = "0000000000000000f000000000000000";
    private const string BuiltinMeshes = "0000000000000000e000000000000000";
    private const long CubeMesh = 10202, CylinderMesh = 10206, SphereMesh = 10207, CapsuleMesh = 10208, PlaneMesh = 10209, QuadMesh = 10210;
    private const int Billboard = 0, Stretch = 1, Horizontal = 2, Vertical = 3, MeshMode = 4, NoDraw = 5;
    private const int AlignView = 0, AlignWorld = 1, AlignLocal = 2, AlignFacing = 3, AlignVelocity = 4;

    private readonly record struct Look(IAssetProvider<TextureAsset>? Texture, colorHDR Tint, ParticleBlendMode Blend, bool Lit, float Emission,
        float NearFade, float SoftEdge, MaterialProvider? Own);

    // the file's soft round default, what a missing or built-in material draws in the file
    private static readonly Look Plain = new(null, colorHDR.White, ParticleBlendMode.Alpha, false, 0f, 0f, 0f, null);

    // tumbles = the file turns its particles about more than the facing axis. worldSize = the slot's scale only
    // spreads the particles, see the scaling mode in UnityWorldParticles
    public static void Renderer(UnityDocument? source, Slot slot, ParticleSystem system, ParticleFlipbook? sheet, bool tumbles, bool worldSize,
        Sources sources, UnityWorldStats stats)
    {
        system.RenderParticles.Value = source == null || (source["m_Enabled"]?.Int(1) ?? 1) != 0;
        int mode = source?["m_RenderMode"]?.Int() ?? Billboard;
        int align = source?["m_RenderAlignment"]?.Int() ?? AlignView;
        var materials = source?["m_Materials"] as UnitySeq;
        var look = LookOf(materials is { Items.Count: > 0 } ? materials.Items[0].Ref : default, sources, stats);

        ParticleRendererBase drawn = mode == MeshMode && source != null && MeshRenderer(source, slot, align, sources, stats) is { } mesh
            ? mesh
            : Quad(source, slot, mode, align, tumbles, stats);
        drawn.System.Target = system;
        drawn.Enabled.Value = system.RenderParticles.Value && mode != NoDraw;
        drawn.SizeSpace.Value = worldSize ? ParticleAxisSpace.World : ParticleAxisSpace.System;
        if (look.Own != null)
        {
            drawn.Material.Target = look.Own;
        }
        else
        {
            drawn.Texture.Target = look.Texture!;
            drawn.Tint.Value = look.Tint;
            drawn.Blend.Value = look.Blend;
            drawn.Lit.Value = look.Lit;
            drawn.Emission.Value = look.Emission;
            if (drawn is ParticleQuadRenderer faced)
            {
                faced.NearFade.Value = look.NearFade;
                faced.SoftEdge.Value = look.SoftEdge;
            }
        }
        drawn.UseFlipbook.Value = sheet != null;
        if (source == null)
            return;
        drawn.CastShadows.Value = (source["m_CastShadows"]?.Int() ?? 0) != 0;
        drawn.MaxScreenSize.Value = MathF.Max(0f, source["m_MaxParticleSize"]?.Float(0.5f) ?? 0.5f);
        drawn.MinScreenSize.Value = MathF.Max(0f, source["m_MinParticleSize"]?.Float() ?? 0f);
        // additive and multiply land the same in any order, a sort would only cost
        bool orderFree = look.Own == null && look.Blend is ParticleBlendMode.Additive or ParticleBlendMode.Multiply;
        drawn.Sort.Value = orderFree ? ParticleSortMode.None : (source["m_SortMode"]?.Int() ?? 0) switch
        {
            1 => ParticleSortMode.ByDistance,
            2 => ParticleSortMode.OldestOnTop,
            3 => ParticleSortMode.NewestOnTop,
            _ => ParticleSortMode.None,
        };
    }

    private static ParticleQuadRenderer Quad(UnityDocument? source, Slot slot, int mode, int align, bool tumbles, UnityWorldStats stats)
    {
        var quad = slot.AttachComponent<ParticleQuadRenderer>();
        quad.Shape.Value = ParticleQuadShape.SoftDot;
        switch (mode)
        {
            case Stretch:
                quad.Alignment.Value = ParticleQuadAlignment.Velocity;
                quad.LengthScale.Value = source?["m_LengthScale"]?.Float(2f) ?? 2f;
                quad.SpeedStretch.Value = source?["m_VelocityScale"]?.Float() ?? 0f;
                if (MathF.Abs(source?["m_CameraVelocityScale"]?.Float() ?? 0f) > 1e-4f)
                    Count(stats, "Particle stretch by camera speed");
                break;
            case Horizontal:
                quad.Alignment.Value = ParticleQuadAlignment.Flat;
                quad.Axis.Value = float3.Up;
                break;
            case Vertical:
                quad.Alignment.Value = ParticleQuadAlignment.Axis;
                quad.Axis.Value = float3.Up;
                break;
            case MeshMode:
                // a quad of the file's own or a mesh the package left out, turned by the particle like a mesh
                quad.Alignment.Value = ParticleQuadAlignment.Rotation;
                break;
            default:
                quad.Alignment.Value = align switch
                {
                    AlignWorld or AlignLocal => ParticleQuadAlignment.Rotation,
                    AlignFacing => ParticleQuadAlignment.FaceCamera,
                    AlignVelocity => ParticleQuadAlignment.Velocity,
                    // a billboard the file turns in all three axes tumbles, flat to the eye it would only roll
                    _ => tumbles ? ParticleQuadAlignment.Rotation : ParticleQuadAlignment.FaceView,
                };
                if (align == AlignVelocity)
                {
                    quad.LengthScale.Value = 1f;
                    quad.SpeedStretch.Value = 0f;
                }
                break;
        }
        return quad;
    }

    // the file's mesh, a primitive of its own or a model's mesh stored with the scene's. null when there is nothing
    // to draw it with, the caller turns quads in its place
    private static ParticleMeshRenderer? MeshRenderer(UnityDocument source, Slot slot, int align, Sources sources, UnityWorldStats stats)
    {
        var reference = source["m_Mesh"]?.Ref ?? default;
        if (reference.IsNull && source["m_Meshes"] is UnitySeq meshes && meshes.Items.Count > 0)
            reference = meshes.Items[0].Ref;
        Component? shape = null;
        if (reference.Guid == BuiltinMeshes)
        {
            switch (reference.FileId)
            {
                case QuadMesh:
                    return null;
                case PlaneMesh:
                    {
                        // the file's plane is ten metres a side lying flat, its face up
                        var plane = slot.AttachComponent<Lumora.Core.Components.Meshes.QuadMesh>();
                        plane.Size.Value = new float2(10f, 10f);
                        plane.Rotation.Value = floatQ.AxisAngle(float3.Right, -MathF.PI * 0.5f);
                        plane.DoubleSided.Value = true;
                        shape = plane;
                        break;
                    }
                case CubeMesh:
                    {
                        var box = slot.AttachComponent<BoxMesh>();
                        box.Size.Value = float3.One;
                        shape = box;
                        break;
                    }
                case SphereMesh:
                    {
                        var sphere = slot.AttachComponent<Lumora.Core.Components.Meshes.SphereMesh>();
                        sphere.Radius.Value = 0.5f;
                        shape = sphere;
                        break;
                    }
                case CylinderMesh:
                    {
                        var cylinder = slot.AttachComponent<Lumora.Core.Components.Meshes.CylinderMesh>();
                        cylinder.Radius.Value = 0.5f;
                        cylinder.Height.Value = 2f;
                        shape = cylinder;
                        break;
                    }
                case CapsuleMesh:
                    {
                        var capsule = slot.AttachComponent<Lumora.Core.Components.Meshes.CapsuleMesh>();
                        capsule.Radius.Value = 0.5f;
                        capsule.Height.Value = 2f;
                        shape = capsule;
                        break;
                    }
            }
        }
        else if (reference.Guid is { Length: > 0 } guid)
        {
            shape = sources.Asset(guid, reference.FileId, "mesh") as Component;
        }
        if (shape == null)
        {
            Count(stats, "Particle meshes not in the package, drawn as quads");
            return null;
        }
        var drawn = slot.AttachComponent<ParticleMeshRenderer>();
        drawn.Mesh.Target = shape;
        drawn.DoubleSided.Value = true;
        drawn.Alignment.Value = align switch
        {
            AlignWorld or AlignLocal => ParticleMeshAlignment.Rotation,
            AlignVelocity => ParticleMeshAlignment.Velocity,
            _ => ParticleMeshAlignment.FaceCamera,
        };
        return drawn;
    }

    // ---------------------------------------------------------------- the material

    private static Look LookOf(UnityRef reference, Sources sources, UnityWorldStats stats)
    {
        if (reference.Guid is not { Length: > 0 } guid || guid == BuiltinExtra)
            return Plain;
        if (sources.Data(guid) is not { } entry || sources.Material(guid) is not { } made || made.Slot.SlotName.Value == "No material")
            return Plain;
        if (made is CustomShaderMaterial)
            return Plain with { Own = made };
        var mat = entry.Data;
        var name = (entry.Shader ?? "").ToLowerInvariant();
        var common = made as ICommonMaterial;
        bool standard = name.Contains("particles/standard", StringComparison.Ordinal);
        bool legacy = !standard && name.Contains("particles/", StringComparison.Ordinal) && !name.StartsWith("mobile/", StringComparison.Ordinal);
        bool lit = name.Contains("standard surface", StringComparison.Ordinal) || name.Contains("vertexlit", StringComparison.Ordinal)
            || !name.Contains("particles", StringComparison.Ordinal) && entry.Family != UnityShaderFamily.Unlit;

        colorHDR tint;
        if (legacy)
            tint = mat.FirstColor("_TintColor") is { } t ? new colorHDR(t.r * 2f, t.g * 2f, t.b * 2f, t.a * 2f) : colorHDR.White;
        else if (name.StartsWith("mobile/", StringComparison.Ordinal))
            tint = colorHDR.White;
        else if (standard)
            tint = mat.FirstColor("_Color") is { } c ? new colorHDR(c.r, c.g, c.b, c.a) : colorHDR.White;
        else
            tint = common?.Color ?? colorHDR.White;

        var blend = standard ? StandardBlend(mat, made, stats) : legacy || name.StartsWith("mobile/", StringComparison.Ordinal) ? NamedBlend(name) : BlendOf(made);
        float emission = lit && mat.Keywords.Contains("_EMISSION") ? 1f : 0f;
        // the standard particle shaders fade near the eye and where they meet the scene when the material asks, one
        // switch for both and a toggle for each
        bool fading = mat.Keywords.Contains("_FADING_ON") || mat.Keywords.Contains("_SOFTPARTICLES_ON");
        float nearFade = fading && mat.Float("_CameraFadingEnabled", 0f) > 0f ? MathF.Max(0f, mat.Float("_CameraFarFadeDistance", 0f)) : 0f;
        float soft = fading && (mat.Float("_SoftParticlesEnabled", 0f) > 0f || mat.Keywords.Contains("_SOFTPARTICLES_ON"))
            ? MathF.Max(0f, mat.Float("_SoftParticlesFarFadeDistance", 1f) - mat.Float("_SoftParticlesNearFadeDistance", 0f))
            : 0f;
        return new Look(common?.MainTexture, tint, blend, lit, emission, nearFade, soft, null);
    }

    // the standard particle shaders keep their mode: opaque, cutout, fade, transparent, additive, subtractive, modulate
    private static ParticleBlendMode StandardBlend(UnityMaterialData mat, MaterialProvider made, UnityWorldStats stats)
    {
        if (!mat.Floats.TryGetValue("_Mode", out float mode))
            return BlendOf(made);
        switch ((int)mode)
        {
            case 0:
                return ParticleBlendMode.Opaque;
            case 1:
                return ParticleBlendMode.Cutout;
            case 3:
                return ParticleBlendMode.Premultiplied;
            case 4:
                return ParticleBlendMode.Additive;
            case 5:
                // takes light away, the nearest we draw darkens by multiplying
                Count(stats, "Particle subtractive blends drawn as multiply");
                return ParticleBlendMode.Multiply;
            case 6:
                return ParticleBlendMode.Multiply;
            default:
                return ParticleBlendMode.Alpha;
        }
    }

    // the older particle shaders say their blend in their name
    private static ParticleBlendMode NamedBlend(string name)
    {
        if (name.Contains("premultiply", StringComparison.Ordinal) || name.Contains("additive-multiply", StringComparison.Ordinal))
            return ParticleBlendMode.Premultiplied;
        if (name.Contains("additive", StringComparison.Ordinal) || name.EndsWith("/blend", StringComparison.Ordinal))
            return ParticleBlendMode.Additive;
        if (name.Contains("multiply", StringComparison.Ordinal))
            return ParticleBlendMode.Multiply;
        return ParticleBlendMode.Alpha;
    }

    private static ParticleBlendMode BlendOf(MaterialProvider made) => (made.TryGetField("BlendMode") as IField<BlendMode>)?.Value switch
    {
        BlendMode.Additive => ParticleBlendMode.Additive,
        BlendMode.Multiply => ParticleBlendMode.Multiply,
        BlendMode.Transparent => ParticleBlendMode.Premultiplied,
        BlendMode.Opaque => ParticleBlendMode.Opaque,
        BlendMode.Cutout => ParticleBlendMode.Cutout,
        _ => ParticleBlendMode.Alpha,
    };

    // ---------------------------------------------------------------- trails

    // the trail module on our trails: how long a point lives as a share of its particle's life, how far apart, its
    // width and colour along it, and the trail material's picture and tint on the system's strands
    public static void Trails(UnityDocument d, UnityDocument? renderer, Slot slot, ParticleSystem system, float particleLife, Sources sources,
        UnityWorldStats stats)
    {
        var module = d["TrailModule"];
        if (module == null || (module["enabled"]?.Int(1) ?? 1) == 0)
            return;
        if ((module["mode"]?.Int() ?? 0) == 1)
            Count(stats, "Particle ribbons drawn as trails");
        var trails = slot.AttachComponent<ParticleTrails>();
        trails.System.Target = system;
        trails.MaxTrails.Value = System.Math.Max(1, system.MaxParticles.Value);
        trails.Ratio.Value = System.Math.Clamp(module["ratio"]?.Float(1f) ?? 1f, 0f, 1f);
        float life = MathF.Max(0.01f, UnityWorldParticles.Range(module["lifetime"], 1f).Mid * particleLife);
        trails.MaxPointAge.Value = life;
        trails.MaxPointsPerTrail.Value = System.Math.Clamp((int)MathF.Ceiling(life * 60f), 16, 1024);
        trails.MinVertexDistance.Value = MathF.Max(0.001f, module["minVertexDistance"]?.Float(0.2f) ?? 0.2f);
        trails.DieWithParticle.Value = (module["dieWithParticles"]?.Int(1) ?? 1) != 0;
        trails.RecordInWorld.Value = (module["worldSpace"]?.Int() ?? 0) != 0;
        trails.ColorInheritance.Value = (module["inheritParticleColor"]?.Int(1) ?? 1) != 0 ? TrailInheritance.Continuous : TrailInheritance.None;
        trails.WidthInheritance.Value = (module["sizeAffectsWidth"]?.Int(1) ?? 1) != 0 ? TrailInheritance.Continuous : TrailInheritance.None;
        trails.UVMode.Value = (module["textureMode"]?.Int() ?? 0) == 0 ? StrandUVMode.StretchAlongStrand : StrandUVMode.TilePerSegment;
        UnityWorldParticles.Keys(module["widthOverTrail"], trails.WidthTimes, trails.WidthValues);
        var gradient = module["colorOverTrail"];
        foreach (var (time, colour) in UnityWorldParticles.Gradient(gradient))
        {
            trails.ColorTimes.Add(time);
            trails.ColorValues.Add(colour);
        }
        if (module["colorOverLifetime"] is { } overLife && UnityWorldParticles.Gradient(overLife).Exists(s => s.Colour.a < 0.999f || s.Colour.r < 0.999f))
            Count(stats, "Particle trail colour over the particle's life");
        var materials = renderer?["m_Materials"] as UnitySeq;
        var look = LookOf(materials is { Items.Count: > 1 } ? materials.Items[1].Ref : default, sources, stats);
        system.StrandTexture.Target = look.Texture!;
        trails.ColorScale.Value = look.Tint;
    }

    private static void Count(UnityWorldStats stats, string name) => stats.Inert[name] = stats.Inert.GetValueOrDefault(name) + 1;
}
