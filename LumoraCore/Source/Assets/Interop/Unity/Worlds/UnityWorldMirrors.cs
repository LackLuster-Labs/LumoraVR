// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// replace the reflection-only renderer with glass fitted to the mesh plane
// mirror cost follows screen coverage and uses the local viewers far plane - xlinka
internal static class UnityWorldMirrors
{
    private const int DefaultLayer = 0;
    private const int PlayerLayer = 9;
    private const int PlayerLocalLayer = 10;
    private const int MirrorReflectionLayer = 18;

    private sealed class Glass
    {
        public float3 Centre;
        public floatQ Turn = floatQ.Identity;
        public float2 Size = float2.One;
    }

    // measured while the meshes still hold their points
    private static readonly ConditionalWeakTable<UnityDocument, Glass> Measured = new();

    public static bool Replaces(UnityWorldNode node)
    {
        if (node.Components == null)
            return false;
        foreach (var d in node.Components)
        {
            if (UnityWorldObjects.IsMirror(d))
                return true;
        }
        return false;
    }

    // objects above a mirror that a converted script or a control switches, each one person's to switch like the
    // mirror itself, when it holds nothing else people share
    private static readonly ConditionalWeakTable<UnityWorldNode, object> Switched = new();

    public static void Measure(IEnumerable<UnityWorldNode> nodes, UnityWorldScripts? scripts = null, List<string>? notes = null)
    {
        var mirrors = new List<UnityWorldNode>();
        foreach (var node in nodes)
        {
            if (node.Components == null)
                continue;
            foreach (var d in node.Components)
            {
                if (!UnityWorldObjects.IsMirror(d))
                    continue;
                if (Plane(node) is { } glass)
                    Measured.AddOrUpdate(d, glass);
                mirrors.Add(node);
            }
        }
        if (scripts == null || mirrors.Count == 0)
            return;
        var switched = new HashSet<UnityWorldNode>();
        foreach (var found in scripts.Behaviours)
            foreach (var target in found.References.Values)
                if (target != null)
                    switched.Add(target);
        foreach (var wire in scripts.Wires)
            foreach (var call in wire.Calls)
                if (call.Method == "SetActive" && call.Node != null)
                    switched.Add(call.Node);
        var hosts = new HashSet<UnityWorldNode>(scripts.Behaviours.Select(b => b.Node));
        var mirrorSet = new HashSet<UnityWorldNode>(mirrors);
        var shared = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var mirror in mirrors)
        {
            for (var above = mirror.Parent; above?.Parent != null; above = above.Parent)
            {
                if (!switched.Contains(above))
                    continue;
                if (HoldsOnlyMirrors(above, mirrorSet, hosts))
                    Switched.AddOrUpdate(above, above);
                else
                    shared.Add(above.Name);
            }
        }
        if (shared.Count > 0)
            notes?.Add(Lumora.Core.Components.Import.UnityImportLocale.MirrorsShared(string.Join(", ", shared)).Resolve());
    }

    // nothing under it but mirrors and plain things: no UI, no pickup, no animator and no script of its own
    private static bool HoldsOnlyMirrors(UnityWorldNode top, HashSet<UnityWorldNode> mirrors, HashSet<UnityWorldNode> hosts)
    {
        var stack = new Stack<UnityWorldNode>();
        stack.Push(top);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (mirrors.Contains(node))
                continue;
            if (node.InUi || hosts.Contains(node))
                return false;
            if (node.Components != null && node.Components.Any(c => UnityWorldObjects.IsPickup(c) || c.ClassId == UnityWorldObjects.AnimatorClass))
                return false;
            foreach (var child in node.Children)
                stack.Push(child);
        }
        return true;
    }

    // the plane the mesh lies in: its normal from the mesh's own normals, or its thinnest side when it has none, and
    // the glass as wide and tall as the points reach across that plane
    private static Glass? Plane(UnityWorldNode node)
    {
        var mesh = node.Renderer?.Mesh;
        if (mesh == null || mesh.VertexCount == 0)
            return null;
        float unit = node.Renderer!.Unit;
        var positions = mesh.RawPositions;
        var min = new float3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new float3(float.MinValue, float.MinValue, float.MinValue);
        var sum = float3.Zero;
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            var p = positions[i] * unit;
            min = new float3(MathF.Min(min.x, p.x), MathF.Min(min.y, p.y), MathF.Min(min.z, p.z));
            max = new float3(MathF.Max(max.x, p.x), MathF.Max(max.y, p.y), MathF.Max(max.z, p.z));
            if (mesh.HasNormals)
                sum += mesh.RawNormals[i];
        }
        var extent = max - min;
        float3 normal;
        if (sum.Length > 1e-3f)
            normal = sum.Normalized;
        else if (extent.z <= extent.x && extent.z <= extent.y)
            normal = float3.Backward;
        else if (extent.y <= extent.x)
            normal = float3.Up;
        else
            normal = float3.Right;
        // our glass faces its slot's -Z, turned onto the mesh's normal and then about it so its up stays nearest the
        // object's own up
        var turn = FromTo(float3.Backward, normal);
        var hint = MathF.Abs(normal.y) < 0.9f ? float3.Up : float3.Forward;
        var wanted = (hint - normal * float3.Dot(hint, normal)).Normalized;
        var up = turn * float3.Up;
        float twist = MathF.Atan2(float3.Dot(float3.Cross(up, wanted), normal), float3.Dot(up, wanted));
        turn = floatQ.AxisAngle(normal, twist) * turn;
        var right = turn * float3.Right;
        up = turn * float3.Up;
        float left = float.MaxValue, rightMost = float.MinValue, bottom = float.MaxValue, top = float.MinValue;
        for (int i = 0; i < mesh.VertexCount; i++)
        {
            var p = positions[i] * unit;
            float x = float3.Dot(p, right), y = float3.Dot(p, up);
            left = MathF.Min(left, x);
            rightMost = MathF.Max(rightMost, x);
            bottom = MathF.Min(bottom, y);
            top = MathF.Max(top, y);
        }
        var centre = (min + max) * 0.5f;
        // the glass sits on the face its normal points out of, so a mirror on a slab reflects from its front
        float depth = float3.Dot(extent, new float3(MathF.Abs(normal.x), MathF.Abs(normal.y), MathF.Abs(normal.z)));
        centre += normal * (depth * 0.5f);
        return new Glass
        {
            Centre = centre,
            Turn = turn,
            Size = new float2(MathF.Max(0.01f, rightMost - left), MathF.Max(0.01f, top - bottom)),
        };
    }

    private static floatQ FromTo(float3 from, float3 to)
    {
        float d = float3.Dot(from, to);
        if (d > 0.99999f)
            return floatQ.Identity;
        if (d < -0.99999f)
            return floatQ.AxisAngle(MathF.Abs(from.y) < 0.9f ? float3.Up : float3.Right, MathF.PI);
        return floatQ.AxisAngle(float3.Cross(from, to), MathF.Acos(System.Math.Clamp(d, -1f, 1f)));
    }

    // the mirror on its object, or on a child turned onto the glass when the mesh lies another way. the object and
    // the mirror switch per person, the file's own on and off stay the shared start
    public static Mirror? Add(UnityWorldNode node, UnityDocument d, Slot slot, UnityWorldStats stats)
    {
        if (!Measured.TryGetValue(d, out var glass))
            glass = new Glass();
        var host = slot;
        bool square = (glass.Centre.LengthSquared < 1e-8f) && MathF.Abs(glass.Turn.w) > 0.99999f;
        if (!square)
        {
            host = slot.AddSlot("Mirror");
            host.LocalPosition.Value = glass.Centre;
            host.LocalRotation.Value = glass.Turn;
        }
        var mirror = host.AttachComponent<Mirror>();
        mirror.Size.Value = glass.Size;
        int resolution = d["mirrorResolution"]?.Int() ?? 0;
        if (resolution > 0)
            mirror.Resolution.Value = System.Math.Clamp(resolution, Mirror.MinimumResolution, Mirror.MaximumResolution);
        // no pixel lights there is the sun and the ambient here, the room lights drop out of the reflection
        mirror.LightsOff.Value = (d["m_DisablePixelLights"]?.Int(1) ?? 1) != 0;
        mirror.UsersOnly.Value = UsersOnly(d["m_ReflectLayers"]?["m_Bits"]?.Long() ?? -1L);
        switch (d["cameraClearFlags"]?.Int() ?? 0)
        {
            case 1:
                mirror.OwnBackground.Value = true;
                mirror.Background.Value = ClearMode.Skybox;
                break;
            case 2:
                mirror.OwnBackground.Value = true;
                mirror.Background.Value = ClearMode.Color;
                var c = d["customClearColor"];
                mirror.BackgroundColor.Value = new color(c?["r"]?.Float() ?? 0f, c?["g"]?.Float() ?? 0f, c?["b"]?.Float() ?? 0f, c?["a"]?.Float(1f) ?? 1f);
                break;
            case 3:
                mirror.OwnBackground.Value = true;
                mirror.Background.Value = ClearMode.DepthOnly;
                break;
            case 4:
                mirror.OwnBackground.Value = true;
                mirror.Background.Value = ClearMode.Nothing;
                break;
        }
        mirror.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
        var own = slot.GetComponent<MirrorSwitch>() ?? slot.AttachComponent<MirrorSwitch>();
        own.Active.DriveTarget(slot.ActiveSelf);
        own.MirrorOn.DriveTarget(mirror.Enabled);
        for (var above = node.Parent; above != null; above = above.Parent)
        {
            if (above.Slot is { IsDestroyed: false } at && Switched.TryGetValue(above, out _) && at.GetComponent<MirrorSwitch>() == null)
                at.AttachComponent<MirrorSwitch>().Active.DriveTarget(at.ActiveSelf);
        }
        stats.Mirrors++;
        return mirror;
    }

    // the file picks layers, ours reflects the room or the people in it. a mask without the default layer that still
    // shows players is a people only mirror
    private static bool UsersOnly(long bits)
    {
        if (bits == -1L || (bits & (1L << DefaultLayer)) != 0)
            return false;
        return (bits & ((1L << PlayerLayer) | (1L << PlayerLocalLayer) | (1L << MirrorReflectionLayer))) != 0;
    }
}
