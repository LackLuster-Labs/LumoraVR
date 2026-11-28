// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.Touch;
using Lumora.Core.Components.Utility;
using Lumora.Core.Assets.Interop.Scripts;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Assets.Interop.Unity;

// import script-only components only where referenced
// converted script objects and pickups need ScriptObjectSync for ownership and events - xlinka
internal sealed class UnityWorldScriptedParts
{
    public const int CameraClass = 20;
    public const int LineRendererClass = 120;
    public const int ParticleRendererClass = 199;
    public const int PositionConstraintClass = 1818360608;
    public const int TrailRendererClass = 96;

    private const int MaxLinePoints = 1024;

    // the objects each constraint is held to, found while the scene's own files are still read
    private static readonly ConditionalWeakTable<UnityDocument, List<(UnityWorldNode Node, float Weight)>> Sources = new();

    private readonly UnityWorldStats _stats;
    private readonly Func<string?, MaterialProvider?> _material;
    private readonly UnityWorldParticleLook.Sources _particles;
    private readonly Func<Slot> _root;
    private readonly List<(UnityDocument Doc, Slot Slot)> _constraints = new();

    public int Cameras, Particles, Trails, Lines, Constraints, Touches;

    // root is where the file's own origin stands, what a world space line is measured from
    public UnityWorldScriptedParts(UnityWorldStats stats, Func<string?, MaterialProvider?> material, Func<Slot> root, UnityWorldParticleLook.Sources particles)
    {
        _stats = stats;
        _material = material;
        _root = root;
        _particles = particles;
    }

    public static bool IsContactReceiver(UnityDocument d)
        => d.ClassId == UnityWorldObjects.MonoBehaviourClass && d["collisionTags"] != null && d["receiverType"] != null && d["allowOthers"] != null;

    // the docs the build still needs once the package's files are let go
    public static bool Kept(UnityDocument d)
        => d.ClassId is CameraClass or LineRendererClass or UnityWorldObjects.ParticleClass or ParticleRendererClass or PositionConstraintClass or TrailRendererClass
            || IsContactReceiver(d);

    // retain trigger colliders referenced by scripts or queried by trigger-aware casts - xlinka
    public static void Harvest(UnityWorldScene scene, UnityWorldScripts scripts)
    {
        var wantedMaterials = scripts.WantedMaterials;
        bool everyTrigger = false;
        var asked = new HashSet<PackageScriptClass>();
        foreach (var found in scripts.Behaviours)
        {
            foreach (var (key, target) in found.References)
            {
                if (target != null && found.Class.Field(key.Split('[')[0])?.Type?.Last is { } type && type.EndsWith("Collider", StringComparison.Ordinal))
                    target.KeepTriggers = true;
            }
            if (asked.Add(found.Class) && AsksForTriggers(found.Class))
                everyTrigger = true;
        }
        if (everyTrigger)
        {
            foreach (var node in UnityWorldScene.All(scene.Roots))
                node.KeepTriggers = true;
        }
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Components == null)
                continue;
            foreach (var d in node.Components)
            {
                bool drawn = d.ClassId is ParticleRendererClass or TrailRendererClass || d.ClassId == LineRendererClass && node.Scripted;
                if (drawn && d["m_Materials"] is UnitySeq materials)
                {
                    foreach (var m in materials.Items)
                    {
                        if (m.Ref.Guid is { Length: > 0 } guid && !guid.StartsWith("0000000000000000", StringComparison.Ordinal))
                            wantedMaterials.Add(guid);
                    }
                }
                // a particle drawn as a model's mesh needs that mesh stored like the ones scripts point at
                if (d.ClassId == ParticleRendererClass && (d["m_RenderMode"]?.Int() ?? 0) == 4)
                {
                    var mesh = d["m_Mesh"]?.Ref ?? default;
                    if (mesh.IsNull && d["m_Meshes"] is UnitySeq meshes && meshes.Items.Count > 0)
                        mesh = meshes.Items[0].Ref;
                    if (mesh.Guid is { Length: > 0 } meshGuid && !meshGuid.StartsWith("0000000000000000", StringComparison.Ordinal))
                        scripts.WantedMeshes.Add((meshGuid, mesh.FileId));
                }
                if (node.Scripted && d.ClassId == PositionConstraintClass && d["m_Sources"] is UnitySeq sources)
                {
                    var found = new List<(UnityWorldNode, float)>();
                    foreach (var item in sources.Items)
                    {
                        if (item["sourceTransform"]?.Ref.FileId is long id and not 0 && scene.NodeOfReference(id) is { } source)
                        {
                            source.Scripted = true;
                            found.Add((source, item["weight"]?.Float(1f) ?? 1f));
                        }
                    }
                    Sources.AddOrUpdate(d, found);
                }
            }
        }
    }

    private static bool AsksForTriggers(PackageScriptClass owner)
    {
        foreach (var method in owner.AllMethods())
        {
            if (method.Body == null)
                continue;
            foreach (var root in PackageScriptWalk.Expressions(method.Body))
            {
                var stack = new Stack<PackageScriptExpression>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var e = stack.Pop();
                    if (e.Kind == PackageScriptExpressionKind.Member && e.Text == "Collide" && e.Target?.Text == "QueryTriggerInteraction")
                        return true;
                    foreach (var child in PackageScriptWalk.Children(e))
                        stack.Push(child);
                }
            }
        }
        return false;
    }

    // one of the scene's components on a built object. particle systems and trails come in everywhere, the rest only
    // where a script reaches them
    public bool Add(UnityWorldNode node, UnityDocument d, Slot slot)
    {
        switch (d.ClassId)
        {
            case UnityWorldObjects.ParticleClass:
                UnityWorldParticles.Add(node, d, slot, _particles, _stats);
                Particles++;
                return true;
            case TrailRendererClass:
                UnityWorldParticles.Trail(d, slot, _material);
                Trails++;
                return true;
        }
        if (!node.Scripted)
            return false;
        switch (d.ClassId)
        {
            case CameraClass:
                AddCamera(d, slot);
                return true;
            case LineRendererClass:
                AddLine(d, slot);
                return true;
            case PositionConstraintClass:
                _constraints.Add((d, slot));
                return true;
        }
        if (IsContactReceiver(d))
        {
            AddTouch(d, slot);
            return true;
        }
        return false;
    }

    // once every object stands
    public void Finish()
    {
        foreach (var (d, slot) in _constraints)
        {
            if (slot.IsDestroyed || !Sources.TryGetValue(d, out var sources))
                continue;
            var held = slot.AttachComponent<TransformConstraint>();
            held.Kind.Value = ConstraintKind.Position;
            held.Weight.Value = d["m_Weight"]?.Float(1f) ?? 1f;
            if (Lanes(d["m_TranslationAtRest"], "x", "y", "z") is { } rest)
                held.RestPosition.Value = new float3(-rest[0], rest[1], rest[2]);
            if (Lanes(d["m_TranslationOffset"], "x", "y", "z") is { } offset)
                held.PositionOffset.Value = new float3(-offset[0], offset[1], offset[2]);
            held.AffectPositionX.Value = (d["m_AffectTranslationX"]?.Int(1) ?? 1) != 0;
            held.AffectPositionY.Value = (d["m_AffectTranslationY"]?.Int(1) ?? 1) != 0;
            held.AffectPositionZ.Value = (d["m_AffectTranslationZ"]?.Int(1) ?? 1) != 0;
            foreach (var (source, weight) in sources)
            {
                if (source.Slot is { IsDestroyed: false } at)
                    held.AddSource(at, weight);
            }
            held.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0 && ((d["m_Active"] ?? d["m_IsContraintActive"])?.Int(1) ?? 1) != 0;
            Constraints++;
        }
        _constraints.Clear();
    }

    private void AddCamera(UnityDocument d, Slot slot)
    {
        var camera = slot.AttachComponent<Camera>();
        bool orthographic = (d["orthographic"]?.Int() ?? 0) != 0;
        camera.Projection.Value = orthographic ? ProjectionType.Orthographic : ProjectionType.Perspective;
        // the file keeps half the height, ours the whole
        camera.OrthographicSize.Value = MathF.Max(0.001f, (d["orthographic size"]?.Float(5f) ?? 5f) * 2f);
        camera.FieldOfView.Value = System.Math.Clamp(d["field of view"]?.Float(60f) ?? 60f, 1f, 179f);
        camera.NearClip.Value = MathF.Max(0.001f, d["near clip plane"]?.Float(0.3f) ?? 0.3f);
        camera.FarClip.Value = MathF.Max(camera.NearClip.Value + 0.01f, d["far clip plane"]?.Float(1000f) ?? 1000f);
        camera.Clear.Value = (d["m_ClearFlags"]?.Int(1) ?? 1) switch
        {
            2 => ClearMode.Color,
            3 => ClearMode.DepthOnly,
            4 => ClearMode.Nothing,
            _ => ClearMode.Skybox,
        };
        if (Lanes(d["m_BackGroundColor"], "r", "g", "b", "a") is { } background)
            camera.BackgroundColor.Value = new color(background[0], background[1], background[2], background[3]);
        camera.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        Cameras++;
    }

    // the points as the file keeps them, in the line's own space or carried into it from the world, and its widths
    private void AddLine(UnityDocument d, Slot slot)
    {
        var line = slot.AttachComponent<LineMesh>();
        bool world = (d["m_UseWorldSpace"]?.Int(1) ?? 1) != 0;
        line.WorldSpace.Value = world;
        var root = world ? _root() : null;
        if (d["m_Positions"] is UnitySeq positions)
        {
            foreach (var item in positions.Items)
            {
                if (line.Points.Count >= MaxLinePoints)
                    break;
                if (Lanes(item, "x", "y", "z") is not { } p)
                    continue;
                var mirrored = new float3(-p[0], p[1], p[2]);
                line.Points.Add(root != null ? root.LocalPointToGlobal(mirrored) : mirrored);
            }
        }
        var parameters = d["m_Parameters"];
        float scale = parameters?["widthMultiplier"]?.Float(1f) ?? 1f;
        float start = scale, end = scale;
        if (parameters?["widthCurve"]?["m_Curve"] is UnitySeq keys && keys.Items.Count > 0)
        {
            start = scale * (keys.Items[0]["value"]?.Float(1f) ?? 1f);
            end = scale * (keys.Items[^1]["value"]?.Float(1f) ?? 1f);
        }
        line.StartWidth.Value = MathF.Max(0f, start);
        line.EndWidth.Value = MathF.Max(0f, end);
        var draw = slot.AttachComponent<MeshRenderer>();
        draw.Mesh.Target = line;
        if (d["m_Materials"] is UnitySeq materials && materials.Items.Count > 0 && _material(materials.Items[0].Ref.Guid) is { } material)
            draw.Material.Target = material;
        draw.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        Lines++;
    }

    // a hand reaching the receiver's shape is a touch on a pad there. a beam from afar is not a contact
    private void AddTouch(UnityDocument d, Slot slot)
    {
        var pad = slot.AttachComponent<TouchPad>();
        pad.AcceptRemoteTouch.Value = false;
        pad.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        var holder = slot.AddSlot("Contact");
        if (Lanes(d["position"], "x", "y", "z") is { } at)
            holder.LocalPosition.Value = new float3(-at[0], at[1], at[2]);
        float radius = MathF.Max(0.005f, d["radius"]?.Float(0.05f) ?? 0.05f);
        float height = d["height"]?.Float(0f) ?? 0f;
        Collider shape;
        if ((d["shapeType"]?.Int() ?? 0) == 1 && height > radius * 2f)
        {
            var capsule = holder.AttachComponent<CapsuleCollider>();
            capsule.Radius.Value = radius;
            capsule.Height.Value = height;
            shape = capsule;
        }
        else
        {
            var sphere = holder.AttachComponent<SphereCollider>();
            sphere.Radius.Value = radius;
            shape = sphere;
        }
        shape.Type.Value = ColliderType.Trigger;
        shape.CharacterCollider.Value = false;
        Touches++;
    }

    // every object a converted script sits on, so its scripts have an owner to agree on and events to hear
    public static ScriptObjectSync SyncOn(Slot slot) => slot.GetComponent<ScriptObjectSync>() ?? slot.AttachComponent<ScriptObjectSync>();

    // a filled picture: how it is cut and how much of it shows
    public static void Fill(UnityDocument d, Slot slot)
    {
        if ((d["m_Type"]?.Int() ?? 0) != 3 || slot.GetComponent<Helio.UI.Image>() is not { } image)
            return;
        int method = d["m_FillMethod"]?.Int(4) ?? 4;
        int origin = d["m_FillOrigin"]?.Int() ?? 0;
        bool clockwise = (d["m_FillClockwise"]?.Int(1) ?? 1) != 0;
        image.FillMethod.Value = method switch
        {
            0 => Helio.UI.ImageFill.Across,
            1 => Helio.UI.ImageFill.Up,
            _ => Helio.UI.ImageFill.Round,
        };
        // across from the right, down from the top, or round the other way
        image.FillReversed.Value = method switch
        {
            0 or 1 => origin == 1,
            _ => !clockwise,
        };
        image.Fill.Value = System.Math.Clamp(d["m_FillAmount"]?.Float(1f) ?? 1f, 0f, 1f);
    }

    private static float[]? Lanes(UnityNode? map, params string[] names)
    {
        if (map == null)
            return null;
        var lanes = new float[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (map[names[i]] is not { } lane)
                return null;
            lanes[i] = lane.Float();
        }
        return lanes;
    }
}
