// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Lumora.Core;
using Lumora.Core.Components.Sockets;

namespace Lumora.Godot.Hooks;

// a renderer a plug is bending wears its own copies of its materials on the bending shader, only while it bends.
// the rest of the time it wears the shared ones untouched, so a plug with no socket near costs nothing and cant look
// any different. the copies take the shared values again every half second because the shared materials get written in
// place, texture streaming swaps pictures and animated values keep moving, and a stale copy would freeze all that - xlinka
internal static class PlugMaterials
{
    private const double RefreshSeconds = 0.5;

    private sealed class Link
    {
        public ShaderMaterial From = null!;
        public ShaderMaterial To = null!;
        public Shader Base = null!;
    }

    private sealed class Copy
    {
        public Material Original = null!;
        public Material Head = null!;
        public readonly List<Link> Chain = new();
        // passes whose bending shader is still compiling. the surface keeps the shared material till none are left,
        // half the passes bent and half not shows the outline peeling off the body
        public int Waiting;
    }

    private sealed class Bend
    {
        public GeometryInstance3D? Instance;
        public readonly Dictionary<int, Copy> Surfaces = new();
        public double NextRefresh;
    }

    private static readonly ConditionalWeakTable<Component, Bend> Bends = new();
    private static readonly Dictionary<Shader, List<StringName>> Uniforms = new();

    private static readonly StringName BaseName = "lumora_plug_base";
    private static readonly StringName AxisName = "lumora_plug_axis";
    private static readonly StringName Control1Name = "lumora_plug_c1";
    private static readonly StringName Control2Name = "lumora_plug_c2";
    private static readonly StringName EndName = "lumora_plug_end";
    private static readonly StringName IntoName = "lumora_plug_into";
    private static readonly StringName Arc0Name = "lumora_plug_arc0";
    private static readonly StringName Arc1Name = "lumora_plug_arc1";
    private static readonly StringName BonesName = "lumora_plug_bones";
    private static readonly int[] NoBones = new int[32];

    public static Material? Filter(Component renderer, GeometryInstance3D? instance, int surface, Material? material)
    {
        if (material == null || instance == null)
            return material;
        var plug = PlugDeforms.For(renderer);
        if (plug == null || !plug.Bending || material is not ShaderMaterial head || head.Shader == null)
        {
            if (Bends.TryGetValue(renderer, out var idle))
                idle.Surfaces.Remove(surface);
            if (plug != null)
                Warm(material);
            return material;
        }
        var bend = Bends.GetOrCreateValue(renderer);
        bend.Instance = instance;
        if (bend.Surfaces.TryGetValue(surface, out var known) && ReferenceEquals(known.Original, material))
            return known.Waiting > 0 ? material : known.Head;
        var copy = MakeCopy(plug, bend, head);
        if (copy == null)
            return material;
        bend.Surfaces[surface] = copy;
        Write(plug, renderer, bend, copy);
        return copy.Waiting > 0 ? material : copy.Head;
    }

    private static void Warm(Material? material)
    {
        for (int guard = 0; guard < 32 && material is ShaderMaterial pass; guard++)
        {
            if (pass.Shader is { } shader)
                PlugShaders.Warm(shader);
            material = pass.NextPass;
        }
    }

    // what the hook itself put on the surface, so its own checks see through the bending copy
    public static Material? Underlying(Component renderer, int surface, Material? current)
        => current != null && Bends.TryGetValue(renderer, out var bend) && bend.Surfaces.TryGetValue(surface, out var copy)
            && ReferenceEquals(copy.Head, current) ? copy.Original : current;

    // every frame a plug bends, from its hook
    public static void Push(Plug plug)
    {
        double now = global::Godot.Time.GetTicksMsec() / 1000.0;
        foreach (var renderer in plug.ActiveRenderers)
        {
            if (renderer == null || renderer.IsDestroyed || !Bends.TryGetValue(renderer, out var bend) || bend.Surfaces.Count == 0)
                continue;
            if (!ReferenceEquals(PlugDeforms.For(renderer), plug))
                continue;
            if (now >= bend.NextRefresh)
            {
                bend.NextRefresh = now + RefreshSeconds;
                if (!Refresh(bend))
                {
                    bend.Surfaces.Clear();
                    PlugDeforms.TellRenderers(plug);
                    continue;
                }
            }
            foreach (var copy in bend.Surfaces.Values)
                Write(plug, renderer, bend, copy);
        }
    }

    private static Copy? MakeCopy(Plug plug, Bend bend, ShaderMaterial head)
    {
        var copy = new Copy { Original = head };
        ShaderMaterial? previous = null;
        Material? source = head;
        for (int guard = 0; guard < 32 && source != null; guard++)
        {
            if (source is not ShaderMaterial from || from.Shader is not { } shader)
            {
                // a pass that isnt a shader material cant bend, it rides along as it is
                if (previous != null)
                    previous.NextPass = source;
                break;
            }
            var to = Clone(from);
            var link = new Link { From = from, To = to, Base = shader };
            var variant = PlugShaders.For(shader, built =>
            {
                if (GodotObject.IsInstanceValid(to) && ReferenceEquals(to.Shader, link.Base))
                    to.Shader = built;
                // the last one in puts the copy on, the hook takes it the next time it picks materials
                if (--copy.Waiting == 0 && bend.Surfaces.ContainsValue(copy) && !plug.IsDestroyed)
                    PlugDeforms.TellRenderers(plug);
            });
            if (variant != null)
                to.Shader = variant;
            else if (!PlugShaders.CanBend(shader) && previous == null)
                return null;
            else if (PlugShaders.CanBend(shader))
                copy.Waiting++;
            if (previous == null)
                copy.Head = to;
            else
                previous.NextPass = to;
            copy.Chain.Add(link);
            previous = to;
            source = from.NextPass;
        }
        return copy.Chain.Count > 0 ? copy : null;
    }

    private static ShaderMaterial Clone(ShaderMaterial source)
    {
        var clone = new ShaderMaterial
        {
            Shader = source.Shader,
            RenderPriority = source.RenderPriority,
        };
        CopyValues(source, clone);
        return clone;
    }

    private static void CopyValues(ShaderMaterial from, ShaderMaterial to)
    {
        if (from.Shader is not { } shader)
            return;
        foreach (var name in UniformsOf(shader))
        {
            var value = from.GetShaderParameter(name);
            if (value.VariantType != Variant.Type.Nil)
                to.SetShaderParameter(name, value);
        }
        if (to.RenderPriority != from.RenderPriority)
            to.RenderPriority = from.RenderPriority;
    }

    private static List<StringName> UniformsOf(Shader shader)
    {
        if (Uniforms.TryGetValue(shader, out var known))
            return known;
        var names = new List<StringName>();
        foreach (var entry in shader.GetShaderUniformList())
        {
            var info = entry.AsGodotDictionary();
            if (info.TryGetValue("name", out var name) && !name.AsString().StartsWith("lumora_plug_", StringComparison.Ordinal))
                names.Add(name.AsStringName());
        }
        Uniforms[shader] = names;
        return names;
    }

    // false = a shared material changed shader underneath, the copy has to be made again
    private static bool Refresh(Bend bend)
    {
        foreach (var copy in bend.Surfaces.Values)
        {
            foreach (var link in copy.Chain)
            {
                if (!GodotObject.IsInstanceValid(link.From) || !ReferenceEquals(link.From.Shader, link.Base))
                    return false;
                CopyValues(link.From, link.To);
            }
        }
        return true;
    }

    private static void Write(Plug plug, Component renderer, Bend bend, Copy copy)
    {
        var instance = bend.Instance;
        if (instance == null || !GodotObject.IsInstanceValid(instance))
            return;
        var path = plug.Path;
        // world into the instances own space, its MODEL_MATRIX. a skinned body sits under its skeleton so this is the
        // skeletons space and the bend lands on the skinned vertex
        var model = instance.GlobalTransform.AffineInverse();
        var forward = model.Basis * new Vector3(path.Forward.x, path.Forward.y, path.Forward.z);
        float scale = forward.Length();
        forward = scale > 1e-8f ? forward / scale : Vector3.Forward;
        var bits = plug.MaskBits(renderer);
        var baseValue = Point(model, path.Origin, path.Weight);
        var axis = new Vector4(forward.X, forward.Y, forward.Z, path.Length * scale);
        var control1 = Point(model, path.Control1, path.CurveLength * scale);
        var control2 = Point(model, path.Control2, plug.UsedRadius * plug.WorldScale * scale);
        var end = Point(model, path.Entry, bits != null ? 1f : 0f);
        var into = Direction(model, path.Into);
        var arc0 = new Vector4(path.ArcLow.x, path.ArcLow.y, path.ArcLow.z, path.ArcLow.w);
        var arc1 = new Vector4(path.ArcHigh.x, path.ArcHigh.y, path.ArcHigh.z, path.ArcHigh.w);
        foreach (var link in copy.Chain)
        {
            var to = link.To;
            if (!GodotObject.IsInstanceValid(to))
                continue;
            to.SetShaderParameter(BaseName, baseValue);
            to.SetShaderParameter(AxisName, axis);
            to.SetShaderParameter(Control1Name, control1);
            to.SetShaderParameter(Control2Name, control2);
            to.SetShaderParameter(EndName, end);
            to.SetShaderParameter(IntoName, into);
            to.SetShaderParameter(Arc0Name, arc0);
            to.SetShaderParameter(Arc1Name, arc1);
            to.SetShaderParameter(BonesName, bits ?? NoBones);
        }
    }

    private static Vector4 Point(in Transform3D model, Lumora.Core.Math.float3 p, float w)
    {
        var at = model * new Vector3(p.x, p.y, p.z);
        return new Vector4(at.X, at.Y, at.Z, w);
    }

    private static Vector4 Direction(in Transform3D model, Lumora.Core.Math.float3 d)
    {
        var dir = (model.Basis * new Vector3(d.x, d.y, d.z)).Normalized();
        return new Vector4(dir.X, dir.Y, dir.Z, 0f);
    }
}
