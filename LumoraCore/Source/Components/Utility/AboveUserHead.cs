// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Utility")]
[DefaultUpdateOrder(3000)]
public class AboveUserHead : Component
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> VerticalOffset = new();

    public readonly SyncRef<Slot> Anchor = new();

    // measure visible skinned head surfaces only because unused bones and hidden toggles distort height - xlinka
    private sealed class HeadPart
    {
        public SkinnedMeshRenderer Renderer = null!;
        public PhosMesh Mesh = null!;
        public int ClearCount;
        public int BindingVersion;
        public bool[] Asked = null!;
        public readonly List<(int Index, Slot Bone)> Bones = new();
        public SkinReach? Reach;
    }

    private Slot? _measuredHead;
    private Slot? _measuredAvatar;
    private int _partsStructure = -1;
    private int _partsHierarchy = -1;
    private double _nextPartsCheck;
    private List<HeadPart> _parts = new();
    private List<HeadPart> _oldParts = new();
    private readonly List<SkinnedMeshRenderer> _renderers = new();
    // every skinned renderer on the body and the mesh it had, loaded or not, so one landing later gets seen
    private readonly List<(SkinnedMeshRenderer Renderer, PhosMesh? Mesh, int ClearCount, int BindingVersion)> _watched = new();
    private ulong _topMeasuredAt = ulong.MaxValue;
    private const ulong TopEvery = 6;

    // follow the head across and down in user-root units, up past standing only once the head stays there
    // cache crown height until visible head geometry changes - xlinka
    private Slot? _standingAvatar;
    private Avatar.AvatarIK? _standingIk;
    private Avatar.QuadrupedIK? _standingFour;
    private ulong _ikLookedAt = ulong.MaxValue;
    private double _wornAt;
    private float _heldHead;
    private float _crown;
    private int _crownSeen;
    private readonly float[] _crowns = new float[CrownReadings];
    private readonly float[] _crownSort = new float[CrownReadings];
    private const int CrownReadings = 12;
    // the first moments on a body are its arrival and first solves
    private const double CrownWaitSeconds = 0.5;
    // which head surfaces showed for the readings, and a change seen once that has to still be there a second later
    private int _readShown;
    private int _pendingShown;
    private bool _placed;
    private float _placedHeight;
    // a new avatar or crown eases in over about a quarter second instead of jumping
    private const float HeightEase = 8f;
    // lowest head height in this span and the one before, so the low covers the last half second to a second
    private float _low = float.PositiveInfinity;
    private float _lastLow = float.PositiveInfinity;
    private double _lowSince = double.NegativeInfinity;
    private const double LowSpanSeconds = 0.5;

    public override void OnInit()
    {
        base.OnInit();
        VerticalOffset.Value = 0.25f;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder == 0)
            UpdateOrder = 3000;
    }

    // world height of the top of what shows on the head. found stays false till something measurable turns up, meshes
    // still loading or a worker still on them
    private float HeadTop(Slot head, Slot? avatar, out bool found)
    {
        double now = World?.Time.TotalTime ?? 0;
        if (head != _measuredHead || avatar != _measuredAvatar || now >= _nextPartsCheck)
        {
            _nextPartsCheck = now + 1;
            RefreshParts(head, avatar);
        }

        found = false;
        float top = head.GlobalPosition.y;
        foreach (var part in _parts)
        {
            if (!Shows(part.Renderer))
                continue;
            var reach = part.Reach ??= SkinReach.For(part.Mesh, part.Asked);
            if (reach == null)
                continue;
            foreach (var (index, bone) in part.Bones)
            {
                if (bone.IsDestroyed || !bone.IsActive)
                    continue;
                var points = reach.Points(index);
                if (points.Length == 0)
                    continue;
                var toWorld = bone.LocalToWorld * part.Renderer.BoneCorrection(part.Mesh, index);
                foreach (var point in points)
                    top = MathF.Max(top, HeightOf(toWorld, point));
                found = true;
            }
        }
        return top;
    }

    // head top as the plate measures it, for callers with no plate to ride -xlinka
    public float HeadTopOf(Slot head)
        => HeadTop(head, Slot?.ActiveUserRoot?.GetRegisteredComponent<Avatar.AvatarEquipManager>()?.EquippedAvatar, out _);

    // only the y row of the full transform, same sums, same order, same w, so it matches the full transforms y
    private static float HeightOf(in float4x4 toWorld, in float3 point)
    {
        float y = toWorld.c0.y * point.x + toWorld.c1.y * point.y + toWorld.c2.y * point.z + toWorld.c3.y * 1f;
        float w = toWorld.c0.w * point.x + toWorld.c1.w * point.y + toWorld.c2.w * point.z + toWorld.c3.w * 1f;
        return y / w;
    }

    private static bool Shows(SkinnedMeshRenderer renderer)
        => !renderer.IsDestroyed && renderer.Enabled.Value && renderer.Slot is { IsDestroyed: false, IsActive: true };

    // the renderers walked again only when the avatar, the head or the slot tree changed, or a mesh landed or
    // reloaded, which changes nothing in the tree. parts whose renderer, mesh and bones didnt move are kept, the tree
    // changes somewhere in the world most seconds
    private void RefreshParts(Slot head, Slot? avatar)
    {
        int structure = Lumora.Core.Slot.StructureEpoch;
        int hierarchy = Lumora.Core.Slot.HierarchyEpoch;
        bool sameBody = head == _measuredHead && avatar == _measuredAvatar && hierarchy == _partsHierarchy;
        if (sameBody && structure == _partsStructure && !MeshesMoved())
            return;
        _measuredHead = head;
        _measuredAvatar = avatar;
        _partsStructure = structure;
        _partsHierarchy = hierarchy;
        (_oldParts, _parts) = (_parts, _oldParts);
        _parts.Clear();
        _watched.Clear();
        _renderers.Clear();
        OwnParts.Components(avatar, _renderers);
        foreach (var renderer in _renderers)
        {
            var mesh = renderer.MeshAsset.Asset?.MeshData;
            _watched.Add((renderer, mesh, mesh?.ClearCount ?? 0, renderer.BoneBindingVersion));
            if (mesh == null || !mesh.HasBoneBindings)
                continue;
            if (sameBody && Kept(renderer, mesh) is { } kept)
            {
                _parts.Add(kept);
                continue;
            }
            int count = mesh.BoneCount;
            HeadPart? part = null;
            for (int i = 0; i < count; i++)
            {
                var bone = renderer.ResolveBone(mesh, i);
                if (bone == null || bone.IsDestroyed || (bone != head && !bone.IsDescendantOf(head)))
                    continue;
                part ??= new HeadPart
                {
                    Renderer = renderer,
                    Mesh = mesh,
                    ClearCount = mesh.ClearCount,
                    BindingVersion = renderer.BoneBindingVersion,
                    Asked = new bool[count]
                };
                part.Asked[i] = true;
                part.Bones.Add((i, bone));
            }
            if (part != null)
                _parts.Add(part);
        }
        _renderers.Clear();
        _oldParts.Clear();
    }

    private HeadPart? Kept(SkinnedMeshRenderer renderer, PhosMesh mesh)
    {
        foreach (var part in _oldParts)
        {
            if (part.Renderer == renderer && part.Mesh == mesh && part.ClearCount == mesh.ClearCount
                && part.BindingVersion == renderer.BoneBindingVersion)
                return part;
        }
        return null;
    }

    private bool MeshesMoved()
    {
        foreach (var (renderer, mesh, clears, bindings) in _watched)
        {
            if (renderer.IsDestroyed || renderer.MeshAsset.Asset?.MeshData != mesh || (mesh != null && mesh.ClearCount != clears)
                || renderer.BoneBindingVersion != bindings)
                return true;
        }
        return false;
    }

    private int ShownHash()
    {
        int hash = 17;
        foreach (var part in _parts)
            hash = hash * 31 + (Shows(part.Renderer) ? RuntimeHelpers.GetHashCode(part.Mesh) : 0);
        return hash;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var userRoot = Slot?.ActiveUserRoot;
        var root = userRoot?.Slot;
        var parent = Slot?.Parent;
        if (userRoot == null || root == null || root.IsDestroyed || parent == null)
            return;
        var manager = userRoot.GetRegisteredComponent<Avatar.AvatarEquipManager>();
        var anchor = Anchor.Target;
        bool anchored = anchor != null && !anchor.IsDestroyed && anchor.IsActive;
        var tracked = userRoot.HeadSlot;
        bool hasTracked = tracked != null && !tracked.IsDestroyed;
        var head = anchored ? anchor : manager?.AvatarHead ?? tracked;
        if (head == null || head.IsDestroyed)
            return;

        ulong frame = World!.Time.UpdateIndex;
        var view = Avatar.AvatarViewLod.Look(root);
        if (view.Level == Avatar.AvatarViewLod.Level.Hidden && !view.RunsThisFrame(frame))
            return;

        float scale = MathF.Max(userRoot.GlobalScale, 0.01f);
        double now = World.Time.TotalTime;
        var avatar = manager?.EquippedAvatar;
        // all of it is in the root's units, so only a different body starts it over, never a size change
        if (!ReferenceEquals(avatar, _standingAvatar))
        {
            _standingAvatar = avatar;
            _standingIk = null;
            _standingFour = null;
            _wornAt = now;
            _heldHead = 0f;
            _crown = 0f;
            _crownSeen = 0;
            _readShown = 0;
            _pendingShown = 0;
        }

        // across = the tracked head, or the head a four-legged body shows. its view is out of the eyes, a long
        // skull puts them well ahead of where the head and its ears are and the plate hung off the snout -xlinka
        float standing = StandingHeight(avatar, root, frame);
        var four = _standingFour is { IsDestroyed: false, Enabled.Value: true } ? _standingFour.HeadBone : null;
        var acrossFrom = anchored ? anchor! : four is { IsDestroyed: false, IsActive: true } ? four : hasTracked ? tracked! : head;
        var across = root.GlobalPointToLocal(acrossFrom.GlobalPosition);
        float headUp = hasTracked ? root.GlobalPointToLocal(tracked!.GlobalPosition).y : across.y;
        if (float.IsFinite(headUp) && headUp > _heldHead)
            _heldHead = headUp;
        if (standing <= 0f)
            standing = _heldHead;
        // a raised floor or a playspace move keeps the head over standing with the body hanging off it, capped at
        // standing the plate sits on the chest. the low of the last second follows it, tiptoes and looking up dont last -xlinka
        // a quarter of standing over the low is no body move, a mover dragging up gets followed straight away
        float low = RecentLow(headUp, now);
        float settled = MathF.Max(standing, headUp - low > standing * 0.25f ? headUp : low);

        bool picture = view.Level == Avatar.AvatarViewLod.Level.StandIn;
        if (_crownSeen >= CrownReadings && !picture && now >= _nextPartsCheck)
        {
            // kept while worn, unless what shows on the head changes and stays changed, a hat toggled on starts the
            // readings over. one look a second, a crowds plates cant afford more
            _nextPartsCheck = now + 1;
            RefreshParts(head, avatar);
            int shown = ShownHash();
            if (shown != _readShown && shown == _pendingShown)
                _crownSeen = 0;
            _pendingShown = shown;
        }

        // sample crown only near upright standing eye height and amortise readings across frames - xlinka
        if (_crownSeen < CrownReadings && !picture && now - _wornAt >= CrownWaitSeconds
            && (head != _measuredHead || avatar != _measuredAvatar || frame < _topMeasuredAt || frame - _topMeasuredAt >= TopEvery))
        {
            _topMeasuredAt = frame;
            float headBone = root.GlobalPointToLocal(head.GlobalPosition).y;
            if ((root.GlobalRotation * float3.Up).y > 0.9f && MathF.Abs(headUp - settled) <= standing * 0.2f && headBone > standing * 0.25f)
            {
                // over the head as tracked, the plate sits on that. off standing a lifted head counts twice
                float crown = (HeadTop(head, avatar, out bool found) - root.GlobalPosition.y) / scale - headUp;
                // readings of one look only, meshes landing one by one start them over until the last is in
                int shown = ShownHash();
                if (shown != _readShown)
                {
                    _readShown = shown;
                    _pendingShown = shown;
                    _crownSeen = 0;
                }
                if (found && float.IsFinite(crown) && crown >= 0f && crown < standing)
                {
                    _crowns[_crownSeen++] = crown;
                    // the middle reading, so one caught mid swing or mid solve moves nothing
                    Array.Copy(_crowns, _crownSort, _crownSeen);
                    Array.Sort(_crownSort, 0, _crownSeen);
                    _crown = _crownSort[_crownSeen / 2];
                }
            }
        }

        // a crouch, a seat or lying down takes the plate down with the head and keeps its gap over it, capped at
        // the settled height so a nod or tiptoes moves nothing -xlinka
        float headBase = float.IsFinite(headUp) ? MathF.Min(settled, headUp) : standing;
        float height = headBase + MathF.Max(VerticalOffset.Value, _crown + 0.12f);
        if (!float.IsFinite(height))
            return;
        _placedHeight = _placed && float.IsFinite(_placedHeight)
            ? _placedHeight + (height - _placedHeight) * (1f - MathF.Exp(-HeightEase * MathF.Max(delta, 0f)))
            : height;
        _placed = true;
        var local = parent.GlobalPointToLocal(root.LocalPointToGlobal(new float3(across.x, _placedHeight, across.z)));

        if ((Slot!.LocalPosition.Value - local).LengthSquared > 1e-10f)
        {
            // under a possibly remote root the gate denies an observer's write and the badge stops tracking the head
            // local-only follow of replicated data, no sync generated, so bypass -xlinka
            using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
            Slot.LocalPosition.SetValueSilently(local, change: true);
        }
    }

    // lowest head height over the last half second to a second. updates skipped past a whole span start it over
    private float RecentLow(float headUp, double now)
    {
        if (!float.IsFinite(headUp))
            return MathF.Min(_low, _lastLow);
        double age = now - _lowSince;
        if (age >= LowSpanSeconds || age < 0)
        {
            _lastLow = age < LowSpanSeconds * 2 && age >= 0 ? _low : float.PositiveInfinity;
            _low = float.PositiveInfinity;
            _lowSince = now;
        }
        _low = MathF.Min(_low, headUp);
        return MathF.Min(_low, _lastLow);
    }

    // eyes over the feet in the root's units, from the height the worn avatar measured itself at. 0 with none
    private float StandingHeight(Slot? avatar, Slot root, ulong frame)
    {
        if (avatar == null || avatar.IsDestroyed)
            return 0f;
        // looked up again now and then, the solver can be put on after the avatar is already worn
        if ((_standingIk == null || _standingIk.IsDestroyed) && (_standingFour == null || _standingFour.IsDestroyed)
            && (frame < _ikLookedAt || frame - _ikLookedAt >= 60))
        {
            _ikLookedAt = frame;
            _standingIk = OwnParts.Component<Avatar.AvatarIK>(avatar);
            _standingFour = Avatar.QuadrupedIK.ActiveOn(avatar);
        }
        // four legs have no person height, the body measures its own eyes standing idle on every machine. without
        // it the plate went by the highest the view had ever been, which only ever goes up -xlinka
        if (_standingFour is { IsDestroyed: false } quad && quad.Enabled.Value)
            return quad.TryGetStandingEye(root, out float eyes) ? eyes : 0f;
        var ik = _standingIk;
        if (ik == null || ik.IsDestroyed || ik.Slot == null || !ik.Enabled.Value)
            return 0f;
        float height = ik.AvatarHeight.Value;
        if (!float.IsFinite(height) || height <= 0.01f)
            return 0f;
        float local = ik.Slot.LocalScaleToSpace(height, root);
        return float.IsFinite(local) && local > 0f ? local : 0f;
    }
}
