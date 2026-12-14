// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Gizmos;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Interaction;

// WHAT A SELECT PRESS POINTS AT
// laser hover only covers actionable targets so a select off hover alone cant pick a floor or wall
// refusals belong to DevToolItem not here -xlinka
internal static class DevToolPick
{
    private const float SurfaceClearance = 0.02f;
    private const float SheetThickness = 0.01f;
    private const float SheetLift = 0.1f;
    private const float TipReach = 0.1f;
    // a flat panel counts as touched this close to its face, either side
    private const float TouchShare = 0.5f;
    // a bigger mesh is tested as its box so a press never stalls on a dense import
    private const int MaxTestedTriangles = 250_000;

    // touched is the canvas element under a tip held on or pushed into a world canvas when that beats the beam and the
    // pokes. element slots all sit on their canvas origin so a poke by origin never finds one, and a tip through the
    // panel casts from behind it and misses the bloody thing completely - xlinka
    public static Slot? Pick(InteractionBeam? laser, bool tipPokes, out Slot? touched)
    {
        touched = null;
        var world = laser?.World;
        if (laser == null || laser.IsDestroyed || world?.RootSlot == null || laser.YieldedToOtherSpace)
            return null;

        var origin = laser.CastOrigin;
        var direction = laser.CastDirection;
        if (direction.LengthSquared < 1e-8f)
            return null;
        direction = direction.Normalized;
        float scale = UserScale(laser);

        Slot? best = null;
        float bestDistance = MathF.Max(laser.MaxDistance.Value, 0.01f);
        float3 surfaceNormal = float3.Zero;

        if (laser.CurrentHitSlot is { IsDestroyed: false } hovered)
        {
            if (laser.CurrentHitPreferred)
                return hovered;
            best = hovered;
            bestDistance = (laser.CurrentHitPoint - origin).Length;
            if (ReferenceEquals(hovered, laser.CurrentColliderHitSlot))
                surfaceNormal = laser.CurrentColliderHitNormal;
        }
        else if (laser.CurrentColliderHitSlot is { IsDestroyed: false } surface)
        {
            best = surface;
            bestDistance = (laser.CurrentColliderHitPoint - origin).Length;
            surfaceNormal = laser.CurrentColliderHitNormal;
        }

        var search = new Search(origin, direction, bestDistance, tipPokes ? laser.Slot.GlobalPosition : (float3?)null, TipReach * scale);
        search.Walk(world.RootSlot, isRoot: true);

        if (search.Drawn != null && (best == null || !LiesOn(search, bestDistance, direction, surfaceNormal, scale)))
        {
            best = search.Drawn;
            bestDistance = search.DrawnDistance;
        }

        // own body last, and only for a select press, the beam passes through it for everything else
        if (laser.Slot?.ActiveUserRoot?.Slot is { } own)
        {
            var body = new Search(origin, direction, bestDistance, null, 0f);
            body.WalkBody(own);
            if (body.Drawn != null)
            {
                best = body.Drawn;
                bestDistance = body.DrawnDistance;
            }
        }

        // the cast starts at the tip in VR so beam and poke distances are measured from one point
        if (search.Touched != null && search.TouchedDistance <= bestDistance
            && (search.Poked == null || search.TouchedDistance <= search.PokedDistance))
            touched = search.Touched;
        if (search.Poked != null && search.PokedDistance < bestDistance)
            best = search.Poked;
        return best;
    }

    // nearest renderer under a ray, collider or not. for tools that work on world content
    // users, tools, gizmos and this machine's own drawing are skipped, the ray goes through them
    public static Component? DrawnUnder(World world, float3 origin, float3 direction, float range, bool skinned)
    {
        if (world.RootSlot == null || direction.LengthSquared < 1e-8f)
            return null;
        var search = new Search(origin, direction.Normalized, range, null, 0f) { WorldOnly = true, Skinned = skinned };
        search.Walk(world.RootSlot, isRoot: true);
        return search.DrawnRenderer;
    }

    private static bool LiesOn(Search search, float surfaceDistance, float3 direction, float3 normal, float scale)
    {
        float gap = surfaceDistance - search.DrawnDistance;
        if (normal.LengthSquared <= 1e-8f)
            return gap <= SurfaceClearance * scale;
        normal = normal.Normalized;
        gap *= MathF.Abs(float3.Dot(direction, normal));
        if (gap <= SurfaceClearance * scale)
            return true;
        return gap <= SheetLift * scale && search.Thickness(normal) <= SheetThickness * scale;
    }

    private static float UserScale(InteractionBeam laser)
    {
        var scale = laser.Slot?.ActiveUserRoot?.Slot?.GlobalScale ?? float3.One;
        float s = (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f;
        return s > 1e-4f ? s : 1f;
    }

    // one tree walk for both. own body left out since the beam passes it and beam and cursor hang there too
    // gizmo chrome too, the laser handles that itself
    private sealed class Search
    {
        private readonly float3 _origin;
        private readonly float3 _direction;
        private readonly float3? _tip;
        private readonly float _reach;

        public bool WorldOnly;
        public bool Skinned;
        public Slot? Drawn;
        public Component? DrawnRenderer;
        public float DrawnDistance;
        private BoundingBox _drawnBox;
        public Slot? Poked;
        public float PokedDistance;
        private int _pokedComponents;
        public Slot? Touched;
        public float TouchedDistance = float.PositiveInfinity;

        public Search(float3 origin, float3 direction, float maxDistance, float3? tip, float reach)
        {
            _origin = origin;
            _direction = direction;
            _tip = tip;
            _reach = reach;
            DrawnDistance = maxDistance;
            PokedDistance = float.PositiveInfinity;
        }

        public void Walk(Slot slot, bool isRoot)
        {
            if (slot.IsDestroyed || !slot.ActiveSelf.Value)
                return;
            // a local slot right under the world root is a local overlay like a notice, viewfinder or script
            // drawings, the beam goes through it
            if (slot.IsLocalElement && (WorldOnly || slot.Parent is { IsRootSlot: true }))
                return;

            var components = slot.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is SlotGizmo or ComponentGizmo || components[i] is UserRoot { IsLocalUserRoot: true })
                    return;
                if (WorldOnly && components[i] is UserRoot or ToolItem)
                    return;
            }

            if (!isRoot)
            {
                // a local renderer like a world text mesh or panel chunk hits like any other and maps to the
                // replicated slot above it
                // its origin is plumbing so the tip doesnt poke it
                for (int i = 0; i < components.Count; i++)
                {
                    if (components[i] is MeshRenderer { IsDestroyed: false } renderer && renderer.Enabled.Value)
                        TestRenderer(slot, renderer);
                    else if (Skinned && components[i] is SkinnedMeshRenderer { IsDestroyed: false } skinned && skinned.Enabled.Value)
                        TestRenderer(slot, skinned);
                    else if (_tip is { } at && components[i] is Helio.UI.Canvas { IsDestroyed: false } canvas && canvas.Enabled.Value
                             && !slot.IsLocalElement)
                        TestTouch(canvas, at);
                }
                if (_tip is { } tip && !slot.IsLocalElement)
                    TestPoke(slot, tip, components.Count);
            }

            var children = slot.Children;
            for (int i = 0; i < children.Count; i++)
                Walk(children[i], isRoot: false);
            // replicated slots keep local children in a separate list
            var localChildren = slot.LocalChildren;
            for (int i = 0; i < localChildren.Count; i++)
                Walk(localChildren[i], isRoot: false);
        }

        // bone hitboxes and solid parts of the wearer, not what they hold or point with
        // a ray starting inside a hitbox is the hand it comes out of
        public void WalkBody(Slot slot)
        {
            if (slot.IsDestroyed || !slot.ActiveSelf.Value || slot.IsLocalElement)
                return;
            var components = slot.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is Grabber or ToolItem or HandTool or InteractionBeam or SlotGizmo or ComponentGizmo)
                    return;
                // skip whats hidden from the local view, the head especially cos a desktop beam starts inside it -xlinka
                if (components[i] is Avatar.LocalViewOverride { Enabled.Value: true, HidesFromOwnView: true })
                    return;
            }
            bool hitbox = ObjectBoundary.IsBodyHitbox(slot);
            for (int i = 0; i < components.Count; i++)
            {
                if (hitbox && components[i] is SphereCollider { Enabled.Value: true } sphere)
                    TestHitbox(slot, sphere.Offset.Value, sphere.Radius.Value, 0f);
                else if (hitbox && components[i] is CapsuleCollider { Enabled.Value: true } capsule)
                    TestHitbox(slot, capsule.Offset.Value, capsule.Radius.Value, MathF.Max(0f, capsule.Height.Value * 0.5f - capsule.Radius.Value));
                else if (components[i] is MeshRenderer { IsDestroyed: false } renderer && renderer.Enabled.Value)
                    TestRenderer(slot, renderer);
            }
            var children = slot.Children;
            for (int i = 0; i < children.Count; i++)
                WalkBody(children[i]);
        }

        private void TestHitbox(Slot slot, in float3 offset, float radius, float reach)
        {
            var o = slot.GlobalPointToLocal(_origin) - offset;
            var d = slot.GlobalPointToLocal(_origin + _direction) - offset - o;
            float closest = MathF.Min(float.PositiveInfinity, HitCapsule(o, d, radius, reach));
            if (closest >= DrawnDistance)
                return;
            Drawn = slot;
            DrawnRenderer = null;
            DrawnDistance = closest;
        }

        // capsule along local Y, centred, reach = distance to each cap centre
        // t is the ray's parameter, with a direction that's one world metre it reads in world metres. infinity for no
        // hit or a start inside
        private static float HitCapsule(in float3 o, in float3 d, float radius, float reach)
        {
            float best = float.PositiveInfinity;
            float a = d.x * d.x + d.z * d.z;
            float b = 2f * (o.x * d.x + o.z * d.z);
            float c = o.x * o.x + o.z * o.z - radius * radius;
            if (c <= 0f && MathF.Abs(o.y) <= reach)
                return best;
            if (a > 1e-10f && c > 0f)
            {
                float disc = b * b - 4f * a * c;
                if (disc >= 0f)
                {
                    float t = (-b - MathF.Sqrt(disc)) / (2f * a);
                    if (t > 0f && MathF.Abs(o.y + t * d.y) <= reach)
                        best = t;
                }
            }
            foreach (float cap in reach > 0f ? new[] { reach, -reach } : new[] { 0f })
            {
                var from = new float3(o.x, o.y - cap, o.z);
                float qa = float3.Dot(d, d);
                float qb = 2f * float3.Dot(from, d);
                float qc = float3.Dot(from, from) - radius * radius;
                if (qc <= 0f)
                    return float.PositiveInfinity;
                float disc = qb * qb - 4f * qa * qc;
                if (disc < 0f)
                    continue;
                float t = (-qb - MathF.Sqrt(disc)) / (2f * qa);
                if (t > 0f && t < best)
                    best = t;
            }
            return best;
        }

        // a tip within reach of a canvas face, either side, cast straight back through the tip from the near side
        // our own panels select whole so theirs are left to the beam
        private void TestTouch(Helio.UI.Canvas canvas, float3 tip)
        {
            var plane = canvas.Slot;
            var normal = plane.Forward;
            if (normal.LengthSquared < 1e-8f)
                return;
            normal = normal.Normalized;
            float depth = MathF.Abs(float3.Dot(tip - plane.GlobalPosition, normal));
            float reach = _reach * TouchShare;
            if (depth > reach || depth >= TouchedDistance
                || plane.GetComponentInParents<Lumora.Core.Components.UI.PanelShell>() != null)
                return;
            if (!canvas.TryResolveUISlot(tip + normal * reach, -normal, out var element, out _) || element == null)
                return;
            Touched = element;
            TouchedDistance = depth;
        }

        private void TestPoke(Slot slot, float3 tip, int componentCount)
        {
            float distance = (slot.GlobalPosition - tip).Length;
            if (distance > _reach)
                return;
            // two origins in one spot like a model and its first child, the one with more components wins
            bool nearer = distance < PokedDistance - 1e-5f;
            bool tied = MathF.Abs(distance - PokedDistance) <= 1e-5f && componentCount > _pokedComponents;
            if (!nearer && !tied)
                return;
            Poked = slot;
            PokedDistance = distance;
            _pokedComponents = componentCount;
        }

        private void TestRenderer(Slot slot, Component renderer)
        {
            if (!SlotBoundsHelper.TryGetRendererLocalBounds(renderer, out var box))
                return;

            // ray in slot space. the direction is one world metre mapped in, so t along it is a world distance at any slot scale
            var localOrigin = slot.GlobalPointToLocal(_origin);
            var localDirection = slot.GlobalPointToLocal(_origin + _direction) - localOrigin;
            if (!RayBox(localOrigin, localDirection, box, out float enter, out bool inside) || enter >= DrawnDistance)
                return;

            var mesh = renderer is MeshRenderer plain ? ConvexHullPointSource.GetMesh(plain.Mesh.Target) : null;
            float distance;
            if (mesh != null && mesh.VertexCount > 0 && TriangleCount(mesh) <= MaxTestedTriangles)
            {
                if (!RayMesh(mesh, localOrigin, localDirection, DrawnDistance, out distance))
                    return;
            }
            else
            {
                // a ray starting inside a box gives no surface position
                if (inside)
                    return;
                distance = enter;
            }

            if (distance < DrawnDistance)
            {
                Drawn = slot;
                DrawnRenderer = renderer;
                DrawnDistance = distance;
                _drawnBox = box;
            }
        }

        // depth of the drawn hit along a world direction, from its box in its slot space
        public float Thickness(float3 normal)
        {
            if (Drawn == null)
                return float.PositiveInfinity;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                var corner = new float3(
                    (i & 1) == 0 ? _drawnBox.Min.x : _drawnBox.Max.x,
                    (i & 2) == 0 ? _drawnBox.Min.y : _drawnBox.Max.y,
                    (i & 4) == 0 ? _drawnBox.Min.z : _drawnBox.Max.z);
                float along = float3.Dot(Drawn.LocalPointToGlobal(corner), normal);
                min = MathF.Min(min, along);
                max = MathF.Max(max, along);
            }
            return max - min;
        }

        private static int TriangleCount(PhosMesh mesh)
        {
            int count = 0;
            foreach (var submesh in mesh.Submeshes)
            {
                if (submesh.Topology == PhosTopology.Triangles)
                    count += submesh.Count;
            }
            return count;
        }

        private static bool RayBox(in float3 origin, in float3 direction, in BoundingBox box, out float enter, out bool inside)
        {
            enter = 0f;
            inside = box.Contains(origin);
            float near = float.NegativeInfinity, far = float.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                float o = axis == 0 ? origin.x : axis == 1 ? origin.y : origin.z;
                float d = axis == 0 ? direction.x : axis == 1 ? direction.y : direction.z;
                float min = axis == 0 ? box.Min.x : axis == 1 ? box.Min.y : box.Min.z;
                float max = axis == 0 ? box.Max.x : axis == 1 ? box.Max.y : box.Max.z;
                if (MathF.Abs(d) < 1e-12f)
                {
                    if (o < min || o > max)
                        return false;
                    continue;
                }
                float t1 = (min - o) / d, t2 = (max - o) / d;
                if (t1 > t2)
                    (t1, t2) = (t2, t1);
                near = MathF.Max(near, t1);
                far = MathF.Min(far, t2);
                if (near > far)
                    return false;
            }
            if (far < 0f)
                return false;
            enter = MathF.Max(near, 0f);
            return true;
        }

        // both faces count, a sheet seen from behind is still the sheet
        private static bool RayMesh(PhosMesh mesh, in float3 origin, in float3 direction, float maxDistance, out float distance)
        {
            distance = maxDistance;
            bool found = false;
            var positions = mesh.RawPositions;
            int vertexCount = mesh.VertexCount;
            foreach (var submesh in mesh.Submeshes)
            {
                if (submesh.Topology != PhosTopology.Triangles)
                    continue;
                var indices = submesh.RawIndices;
                int end = System.Math.Min(submesh.Count * 3, indices.Length);
                for (int i = 0; i + 2 < end; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount)
                        continue;
                    if (RayTriangle(origin, direction, positions[a], positions[b], positions[c], out float t) && t < distance)
                    {
                        distance = t;
                        found = true;
                    }
                }
            }
            return found;
        }

        private static bool RayTriangle(in float3 origin, in float3 direction, in float3 a, in float3 b, in float3 c, out float t)
        {
            t = 0f;
            var edge1 = b - a;
            var edge2 = c - a;
            var p = float3.Cross(direction, edge2);
            float det = float3.Dot(edge1, p);
            if (MathF.Abs(det) < 1e-12f)
                return false;
            float inverse = 1f / det;
            var s = origin - a;
            float u = float3.Dot(s, p) * inverse;
            if (u < 0f || u > 1f)
                return false;
            var q = float3.Cross(s, edge1);
            float v = float3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f)
                return false;
            t = float3.Dot(edge2, q) * inverse;
            return t >= 0f;
        }
    }
}
