// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.Avatar;

// One-time reparenting by bone name after hips alignment. The result is saved as slots; loading does not relink it.
[ComponentCategory("Avatar")]
public class ArmatureLink : Component
{
    // a user's root stands for the avatar on it
    public readonly SyncRef<Slot> Avatar;

    // garment root, everything under it is searched for bones
    public readonly SyncRef<Slot> Clothing;

    // off for a garment already fitted where it stands, its bones only change parents
    public readonly Sync<bool> Align;

    public readonly Sync<ArmatureLinkOffsets> KeepOffsets;

    public readonly Sync<string> NamePrefix;
    public readonly Sync<string> NameSuffix;

    // dropped by a hand with its hips near a body, the garment links onto that body
    public readonly Sync<bool> LinkOnDrop;

    public readonly Sync<int> LinkedBones;
    public readonly Sync<int> UnmatchedBones;
    public readonly Sync<string> Unmatched;

    public ArmatureLink()
    {
        Avatar = new SyncRef<Slot>(this);
        Clothing = new SyncRef<Slot>(this);
        Align = new Sync<bool>(this, true);
        KeepOffsets = new Sync<ArmatureLinkOffsets>(this, ArmatureLinkOffsets.Auto);
        NamePrefix = new Sync<string>(this, "");
        NameSuffix = new Sync<string>(this, "");
        LinkOnDrop = new Sync<bool>(this, true);
        LinkedBones = new Sync<int>(this, 0);
        UnmatchedBones = new Sync<int>(this, 0);
        Unmatched = new Sync<string>(this, "");
    }

    // Auto keeps a bone where the lined up garment had it while its within 15% of its own length of the body bone,
    // capped at 2% of hips height, about 2 cm on a person, and turned at most 10 degrees. thats a fit tweak
    // further off is a garment cut for other proportions or another pose and it snaps onto the body -xlinka
    private const float KeepShareOfBone = 0.15f;
    private const float KeepShareOfHips = 0.02f;
    private const float KeepTurnDegrees = 10f;

    // within 5% the two were made the same size and the rest is proportions, sizing would only thin the garment
    private const float SameSize = 0.05f;

    private static readonly LocaleText Step = LocaleText.Keyed("Undo.Step.LinkArmature", "Link Armature");

    public override void OnAttach()
    {
        base.OnAttach();
        Clothing.Target ??= Slot;
    }

    public override void OnStart()
    {
        base.OnStart();
        Clothing.OnTargetChange += _ => WatchDrop();
        WatchDrop();
    }

    public override void OnDestroy()
    {
        UnwatchDrop();
        base.OnDestroy();
    }

    [SyncMethod]
    public void Link() => Run(undo: true);

    // imports are one step of their own, a step per link inside one would undo half an avatar
    internal void LinkForImport() => Run(undo: false);

    private sealed class Pair
    {
        public Slot Garment = null!;
        public Slot Body = null!;
        public int Up = -1;
        public string Key = "";
        public float3 Position;
        public floatQ Rotation;
        public float3 Scale;
        // garment bone in the body bone's frame once placed
        public floatQ Placed = floatQ.Identity;
    }

    private void Run(bool undo)
    {
        var avatar = BodyOf(Avatar.Target);
        var clothing = Clothing.Target;
        if (avatar == null || avatar.IsDestroyed || clothing == null || clothing.IsDestroyed)
        {
            Logger.Warn("ArmatureLink: set both an avatar and a clothing slot before linking");
            return;
        }
        if (ReferenceEquals(avatar, clothing) || avatar.IsDescendantOf(clothing))
        {
            Logger.Warn("ArmatureLink: the avatar is inside the clothing, nothing to link onto");
            return;
        }
        if (!MayLink(avatar, clothing))
            return;

        var bodyBones = BodyBones(avatar, clothing);
        var garmentBones = GarmentBones(clothing, avatar);
        var pairs = Match(avatar, clothing, bodyBones, garmentBones, out var unmatched, out var topUnmatched);
        bool rootPaired = RootPaired(avatar, clothing);
        bool alreadyOn = ReferenceEquals(clothing.Parent, avatar) || clothing.IsDescendantOf(avatar);
        if (pairs.Count == 0 && alreadyOn)
        {
            Logger.Debug("ArmatureLink: nothing left to link, the garment is already on");
            return;
        }

        var history = undo ? UndoManager.ForLocalUser(World) : null;
        var steps = new List<IUndoBatch>();
        var watched = new List<SlotTransformUndoBatch>();
        void Watch(Slot slot)
        {
            if (history != null && SlotTransformUndoBatch.Begin(slot, Step) is { } batch)
                watched.Add(batch);
        }
        Watch(clothing);
        foreach (var pair in pairs)
            Watch(pair.Garment);

        var held = HoldRestPose(avatar, bodyBones);
        int placed = 0;
        var mode = KeepOffsets.Value;
        try
        {
            if (Align.Value)
                LineUp(avatar, clothing, pairs, rootPaired);

            foreach (var pair in pairs)
            {
                pair.Position = pair.Garment.GlobalPosition;
                pair.Rotation = pair.Garment.GlobalRotation;
                pair.Scale = pair.Garment.GlobalScale;
            }
            float hips = HipsHeight(avatar, pairs);
            for (int i = 0; i < pairs.Count; i++)
            {
                var pair = pairs[i];
                var body = pair.Body;
                if (pair.Garment.IsDestroyed || body.IsDestroyed)
                    continue;
                bool keep = mode == ArmatureLinkOffsets.Yes || mode == ArmatureLinkOffsets.Auto && Close(pairs, i, hips);
                pair.Placed = keep ? (body.GlobalRotation.Inverse * pair.Rotation).Normalized : SnapTurn(pairs, i);
                pair.Garment.SetParent(body, preserveGlobalTransform: false);
                if (!ReferenceEquals(pair.Garment.Parent, body))
                    continue;
                var bodyScale = body.GlobalScale;
                pair.Garment.LocalPosition.Value = keep ? body.GlobalPointToLocal(pair.Position) : float3.Zero;
                pair.Garment.LocalRotation.Value = pair.Placed;
                pair.Garment.LocalScale.Value = Divide(pair.Scale, bodyScale);
                placed++;
            }

            if (!alreadyOn && !clothing.IsDestroyed)
                clothing.SetParent(avatar, preserveGlobalTransform: true);
        }
        finally
        {
            PutBack(held);
        }

        if (history != null)
        {
            foreach (var batch in watched)
            {
                if (batch.Commit() is { } done)
                    steps.Add(done);
            }
        }
        // shape links the garment brought for a body it didnt ship with follow this body's meshes from here on, so a
        // body slider moves the garment with it
        foreach (var shapes in clothing.GetComponentsInChildren<BlendShapeLink>())
        {
            if (shapes.FindSource(avatar, clothing) is not { } mesh)
                continue;
            var before = shapes.Source.Value;
            shapes.Source.Target = mesh;
            if (history != null)
                steps.Add(new FieldEditUndoBatch(shapes.Source, before, shapes.Source.Value, Step, mergeable: false));
        }
        // the body's own shape switches meant for every mesh it wears take the garment's meshes in as well
        foreach (var driver in OwnParts.Components<BlendShapeSwitchDriver>(avatar))
            driver.Rescan();
        foreach (var driver in OwnParts.Components<BlendShapeCurveDriver>(avatar))
            driver.Rescan();
        Readout(LinkedBones, placed, steps, history);
        Readout(UnmatchedBones, unmatched.Count, steps, history);
        Readout(Unmatched, Names(unmatched, topUnmatched), steps, history);
        if (history != null && steps.Count > 0)
            history.Record(CompositeUndoBatch.Combine(Step, steps));

        Logger.Debug($"ArmatureLink: linked {placed} bones ({mode}), {unmatched.Count} unmatched, align={Align.Value}");
    }

    private static void Readout<T>(Sync<T> field, T value, List<IUndoBatch> steps, UndoManager? history)
    {
        var before = field.Value;
        if (EqualityComparer<T>.Default.Equals(before, value))
            return;
        field.Value = value;
        if (history != null)
            steps.Add(new FieldEditUndoBatch(field, before, value, Step, mergeable: false));
    }

    // no consent from the wearer = no link into their body, same for a garment another user wears
    private bool MayLink(Slot avatar, Slot clothing)
    {
        var me = World?.LocalUser;
        if (SessionEditConsent.Refuses(avatar, me) || SessionEditConsent.Refuses(clothing, me))
        {
            Logger.Warn($"ArmatureLink: '{avatar.SlotName.Value}' is part of someone else, ask them first");
            return false;
        }
        if (World?.DataModelPermissions is { } gate && !gate.AllowsPlacingUnder(clothing, avatar))
        {
            Logger.Warn($"ArmatureLink: not allowed to put '{clothing.SlotName.Value}' on '{avatar.SlotName.Value}'");
            return false;
        }
        return true;
    }

    // a user's root stands for the avatar on it. a root with no avatar on has no bones to link to, just tracking slots
    // that happen to be called Head
    private static Slot? BodyOf(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed || slot.GetComponent<UserRoot>() is not { } user)
            return slot;
        AvatarForm? first = null;
        foreach (var form in OwnParts.Components<AvatarForm>(slot))
        {
            if (ReferenceEquals(form.Wearer, user))
                return form.Slot;
            first ??= form;
        }
        return first?.Slot;
    }

    // the skeleton its solver poses, else one on the body or above it for a body named by its hips, else any under
    // it, else every slot. a garment linked earlier hangs its skeleton under the body too and a second garments skirt
    // cant land on the first ones -xlinka
    private static HashSet<Slot> BodyBones(Slot avatar, Slot clothing)
    {
        var bones = new HashSet<Slot>();
        bool Worn(Slot s) => ReferenceEquals(s, clothing) || s.IsDescendantOf(clothing);
        void Take(SkeletonBuilder? skeleton)
        {
            if (skeleton == null || skeleton.IsDestroyed || Worn(skeleton.Slot))
                return;
            for (int i = 0; i < skeleton.BoneSlots.Count; i++)
            {
                var bone = skeleton.BoneSlots[i];
                if (bone != null && !bone.IsDestroyed && (ReferenceEquals(bone, avatar) || bone.IsDescendantOf(avatar)) && !Worn(bone))
                    bones.Add(bone);
            }
        }
        Take(OwnParts.Component<AvatarIK>(avatar)?.Skeleton.Target);
        foreach (var skeleton in avatar.GetComponents<SkeletonBuilder>())
            Take(skeleton);
        for (var up = avatar.Parent; up != null; up = up.Parent)
        {
            foreach (var skeleton in up.GetComponents<SkeletonBuilder>())
                Take(skeleton);
        }
        if (bones.Count > 0)
            return bones;
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(avatar))
            Take(skeleton);
        if (bones.Count > 0)
            return bones;
        foreach (var slot in OwnParts.Descendants(avatar))
        {
            if (!Worn(slot))
                bones.Add(slot);
        }
        return bones;
    }

    private static HashSet<Slot> GarmentBones(Slot clothing, Slot avatar)
    {
        var bones = new HashSet<Slot>();
        void Take(SkeletonBuilder skeleton)
        {
            if (skeleton.IsDestroyed)
                return;
            for (int i = 0; i < skeleton.BoneSlots.Count; i++)
            {
                var bone = skeleton.BoneSlots[i];
                if (bone != null && !bone.IsDestroyed && bone.IsDescendantOf(clothing))
                    bones.Add(bone);
            }
        }
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(clothing))
            Take(skeleton);
        for (var up = clothing.Parent; up != null && !ReferenceEquals(up, avatar) && !avatar.IsDescendantOf(up); up = up.Parent)
        {
            foreach (var skeleton in up.GetComponents<SkeletonBuilder>())
                Take(skeleton);
        }
        if (bones.Count > 0)
            return bones;
        foreach (var slot in OwnParts.Descendants(clothing))
            bones.Add(slot);
        return bones;
    }

    // top down over the garment, a bone only looks for its name under the body bone its nearest linked parent went
    // to so a hat held in a hand stays in the hand. shallowest body bone of that name wins
    private List<Pair> Match(Slot avatar, Slot clothing, HashSet<Slot> bodyBones, HashSet<Slot> garmentBones, out List<Slot> unmatched,
        out List<Slot> topUnmatched)
    {
        var index = new Dictionary<string, List<(Slot Bone, int Depth)>>(StringComparer.Ordinal);
        foreach (var bone in bodyBones)
        {
            var key = ArmatureLinkNames.Key(bone.SlotName.Value);
            if (key.Length == 0 || ArmatureLinkNames.IsContainer(key))
                continue;
            if (!index.TryGetValue(key, out var list))
                index[key] = list = new List<(Slot, int)>(1);
            list.Add((bone, DepthUnder(bone, avatar)));
        }

        var pairs = new List<Pair>();
        unmatched = new List<Slot>();
        topUnmatched = new List<Slot>();
        string prefix = NamePrefix.Value ?? "";
        string suffix = NameSuffix.Value ?? "";
        var pending = new Stack<(Slot Slot, int Up, bool UnderUnmatched)>();
        for (int i = clothing.ChildCount - 1; i >= 0; i--)
            pending.Push((clothing.Children[i], -1, false));
        while (pending.Count > 0)
        {
            var (slot, up, underUnmatched) = pending.Pop();
            if (slot == null || slot.IsDestroyed)
                continue;
            int next = up;
            bool nextUnder = underUnmatched;
            var key = ArmatureLinkNames.Key(slot.SlotName.Value, prefix, suffix);
            if (key.Length > 0 && !ArmatureLinkNames.IsContainer(key))
            {
                var scope = up >= 0 ? pairs[up].Body : null;
                var body = Pick(index, key, scope);
                if (body != null)
                {
                    pairs.Add(new Pair { Garment = slot, Body = body, Up = up, Key = key });
                    next = pairs.Count - 1;
                    nextUnder = false;
                }
                else if (garmentBones.Contains(slot))
                {
                    unmatched.Add(slot);
                    if (!underUnmatched)
                        topUnmatched.Add(slot);
                    nextUnder = true;
                }
            }
            for (int i = slot.ChildCount - 1; i >= 0; i--)
                pending.Push((slot.Children[i], next, nextUnder));
        }
        return pairs;
    }

    // only the top of each unmatched branch, a skirt instead of every link in it
    private static string Names(List<Slot> unmatched, List<Slot> top)
    {
        const int Shown = 6;
        if (unmatched.Count == 0 || top.Count == 0)
            return "";
        var text = new StringBuilder();
        for (int i = 0; i < top.Count && i < Shown; i++)
        {
            if (i > 0)
                text.Append(", ");
            text.Append(top[i].SlotName.Value);
        }
        int more = unmatched.Count - global::System.Math.Min(top.Count, Shown);
        if (more > 0)
            text.Append(" +").Append(more);
        return text.ToString();
    }

    private static Slot? Pick(Dictionary<string, List<(Slot Bone, int Depth)>> index, string key, Slot? scope)
    {
        if (!index.TryGetValue(key, out var list))
            return null;
        Slot? best = null;
        int bestDepth = int.MaxValue;
        foreach (var (bone, depth) in list)
        {
            if (bone.IsDestroyed || scope != null && (ReferenceEquals(bone, scope) || !bone.IsDescendantOf(scope)))
                continue;
            if (depth < bestDepth)
            {
                best = bone;
                bestDepth = depth;
            }
        }
        return best;
    }

    private static int DepthUnder(Slot slot, Slot root)
    {
        int depth = 0;
        for (var at = slot; at != null && !ReferenceEquals(at, root); at = at.Parent)
            depth++;
        return depth;
    }

    // garment root named after the body bone it goes on, like a garment's own hips linking to the body's hips
    private bool RootPaired(Slot avatar, Slot clothing)
    {
        var key = ArmatureLinkNames.Key(clothing.SlotName.Value, NamePrefix.Value, NameSuffix.Value);
        return key.Length > 0 && !ArmatureLinkNames.IsContainer(key) && key == ArmatureLinkNames.Key(avatar.SlotName.Value);
    }

    // LINING UP
    // turn comes from where the hips nearest linked bones sit around them, spine and legs, never the hips own axes.
    // two rigs roll their bones differently, of course, and legs and spine stand still whatever pose the arms were
    // made in
    // size comes from the median ratio of linked bone lengths -xlinka
    private static void LineUp(Slot avatar, Slot clothing, List<Pair> pairs, bool rootPaired)
    {
        int anchor = Anchor(avatar, pairs, rootPaired, out bool onRoot);
        if (anchor < 0 && !onRoot)
            return;
        var garmentAt = onRoot ? clothing : pairs[anchor].Garment;
        var bodyAt = onRoot ? avatar : pairs[anchor].Body;
        var from = garmentAt.GlobalPosition;
        var to = bodyAt.GlobalPosition;

        var offsets = new List<(float3 Garment, float3 Body)>();
        var level = new List<int>();
        var near = new HashSet<int> { anchor };
        for (int depth = 0; depth < 3 && !Spread(offsets); depth++)
        {
            level.Clear();
            for (int i = 0; i < pairs.Count; i++)
            {
                if (!near.Contains(i) && near.Contains(pairs[i].Up))
                    level.Add(i);
            }
            if (level.Count == 0)
                break;
            foreach (int i in level)
            {
                near.Add(i);
                offsets.Add((pairs[i].Garment.GlobalPosition - from, pairs[i].Body.GlobalPosition - to));
            }
        }

        var frames = (bodyAt.GlobalRotation * garmentAt.GlobalRotation.Inverse).Normalized;
        floatQ turn;
        if (Spread(offsets))
            turn = FitTurn(offsets, frames);
        else if (offsets.Count > 0 && offsets[0].Garment.LengthSquared > 1e-12f && offsets[0].Body.LengthSquared > 1e-12f)
            turn = (FromTo(frames * offsets[0].Garment, offsets[0].Body) * frames).Normalized;
        else
            turn = frames;

        float size = Size(avatar, clothing, pairs, garmentAt, bodyAt);
        if (float3.Distance(from, to) < 1e-6f && TurnDegrees(turn) < 1e-3f && size == 1f)
            return;

        var rootPosition = clothing.GlobalPosition;
        var rootRotation = clothing.GlobalRotation;
        var rootScale = clothing.GlobalScale;
        clothing.GlobalScale = rootScale * size;
        clothing.GlobalRotation = (turn * rootRotation).Normalized;
        clothing.GlobalPosition = to + turn * ((rootPosition - from) * size);
    }

    private static int Anchor(Slot avatar, List<Pair> pairs, bool rootPaired, out bool onRoot)
    {
        onRoot = false;
        var hips = (OwnParts.Component<HumanoidRig>(avatar) ?? OwnParts.Above<HumanoidRig>(avatar))?.TryGetBone(BodyNode.Hips);
        if (hips != null)
        {
            for (int i = 0; i < pairs.Count; i++)
            {
                if (ReferenceEquals(pairs[i].Body, hips))
                    return i;
            }
        }
        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].Key is "hips" or "hip" or "pelvis")
                return i;
        }
        if (rootPaired)
        {
            onRoot = true;
            return -1;
        }
        int best = -1, most = -1;
        for (int i = 0; i < pairs.Count; i++)
        {
            if (pairs[i].Up != -1)
                continue;
            int under = 0;
            for (int j = 0; j < pairs.Count; j++)
            {
                for (int k = pairs[j].Up; k >= 0; k = pairs[k].Up)
                {
                    if (k == i)
                    {
                        under++;
                        break;
                    }
                }
            }
            if (under > most)
            {
                most = under;
                best = i;
            }
        }
        return best;
    }

    private static bool Spread(List<(float3 Garment, float3 Body)> offsets)
    {
        const float Sin10 = 0.17365f;
        for (int a = 0; a < offsets.Count; a++)
        {
            for (int b = a + 1; b < offsets.Count; b++)
            {
                var u = offsets[a].Garment;
                var v = offsets[b].Garment;
                float lengths = u.Length * v.Length;
                if (lengths > 1e-12f && float3.Cross(u, v).Length > Sin10 * lengths)
                    return true;
            }
        }
        return false;
    }

    private static float Size(Slot avatar, Slot clothing, List<Pair> pairs, Slot garmentAt, Slot bodyAt)
    {
        var ratios = new List<float>();
        foreach (var pair in pairs)
        {
            if (pair.Up < 0)
                continue;
            var up = pairs[pair.Up];
            float garment = float3.Distance(pair.Garment.GlobalPosition, up.Garment.GlobalPosition);
            float body = float3.Distance(pair.Body.GlobalPosition, up.Body.GlobalPosition);
            if (garment > 1e-6f && body > 1e-6f)
                ratios.Add(body / garment);
        }
        float size;
        if (ratios.Count > 0)
        {
            ratios.Sort();
            size = ratios.Count % 2 == 1 ? ratios[ratios.Count / 2] : 0.5f * (ratios[ratios.Count / 2 - 1] + ratios[ratios.Count / 2]);
        }
        else
        {
            float garmentHips = float3.Dot(garmentAt.GlobalPosition - clothing.GlobalPosition, clothing.GlobalRotation * float3.Up);
            float bodyHips = float3.Dot(bodyAt.GlobalPosition - avatar.GlobalPosition, avatar.GlobalRotation * float3.Up);
            size = garmentHips > 1e-3f && bodyHips > 1e-3f ? bodyHips / garmentHips : 1f;
        }
        if (!float.IsFinite(size) || size <= 0f || MathF.Abs(size - 1f) <= SameSize)
            return 1f;
        return size;
    }

    // body hips height above the root, the yardstick for how far a fit tweak can go. measured from the avatar root
    // even when the link names a bone, garment hips onto body hips
    private static float HipsHeight(Slot avatar, List<Pair> pairs)
    {
        var root = OwnParts.Above<AvatarForm>(avatar)?.Slot ?? avatar;
        var hips = (OwnParts.Component<HumanoidRig>(avatar) ?? OwnParts.Above<HumanoidRig>(avatar))?.TryGetBone(BodyNode.Hips);
        if (hips == null)
        {
            int anchor = Anchor(avatar, pairs, false, out _);
            hips = anchor >= 0 ? pairs[anchor].Body : null;
        }
        if (hips != null)
        {
            float height = float3.Dot(hips.GlobalPosition - root.GlobalPosition, root.GlobalRotation * float3.Up);
            if (height > 1e-3f)
                return height;
        }
        float longest = 0f;
        foreach (var pair in pairs)
        {
            if (pair.Up >= 0)
                longest = MathF.Max(longest, float3.Distance(pair.Body.GlobalPosition, pairs[pair.Up].Body.GlobalPosition));
        }
        return longest > 0f ? longest * 2f : 1f;
    }

    private static bool Close(List<Pair> pairs, int i, float hips)
    {
        var pair = pairs[i];
        float bone = pair.Up >= 0 ? float3.Distance(pair.Body.GlobalPosition, pairs[pair.Up].Body.GlobalPosition) : hips;
        float reach = MathF.Max(1e-4f, MathF.Min(KeepShareOfBone * bone, KeepShareOfHips * hips));
        if (float3.Distance(pair.Position, pair.Body.GlobalPosition) > reach)
            return false;
        return TurnDegrees(pair.Body.GlobalRotation.Inverse * pair.Rotation) <= KeepTurnDegrees;
    }

    // preserve rig roll while aligning linked children
    // bones with fewer than two children inherit parent roll rather than their authored pose angle - xlinka
    private static floatQ SnapTurn(List<Pair> pairs, int i)
    {
        var pair = pairs[i];
        var bodyTurn = pair.Body.GlobalRotation;
        floatQ start;
        if (pair.Up >= 0)
        {
            var up = pairs[pair.Up];
            var garmentLocal = up.Rotation.Inverse * pair.Rotation;
            var bodyLocal = up.Body.GlobalRotation.Inverse * bodyTurn;
            start = (bodyLocal.Inverse * up.Placed * garmentLocal).Normalized;
        }
        else
        {
            start = (bodyTurn.Inverse * pair.Rotation).Normalized;
        }
        var offsets = new List<(float3 Garment, float3 Body)>();
        for (int j = i + 1; j < pairs.Count; j++)
        {
            if (pairs[j].Up != i)
                continue;
            var garment = start * (pair.Rotation.Inverse * (pairs[j].Position - pair.Position));
            var body = bodyTurn.Inverse * (pairs[j].Body.GlobalPosition - pair.Body.GlobalPosition);
            if (garment.LengthSquared > 1e-12f && body.LengthSquared > 1e-12f)
                offsets.Add((garment, body));
        }
        if (Spread(offsets))
            return (FitTurn(offsets, floatQ.Identity) * start).Normalized;
        if (offsets.Count > 0)
            return (FromTo(offsets[0].Garment, offsets[0].Body) * start).Normalized;
        return start;
    }

    // WORN BODIES
    // a worn body gets posed by its solver every frame so the link gets worked out on the rest pose it was put on in,
    // this machine only, and the pose goes back after
    private static List<(Slot Bone, float3 Position, floatQ Rotation)>? HoldRestPose(Slot avatar, HashSet<Slot> bones)
    {
        var form = OwnParts.Above<AvatarForm>(avatar);
        if (form?.Wearer == null)
            return null;
        var ik = OwnParts.Component<AvatarIK>(form.Slot);
        if (ik == null || ik.IsDestroyed || !ik.HasRestPose)
            return null;
        var held = new List<(Slot, float3, floatQ)>(bones.Count);
        foreach (var bone in bones)
            held.Add((bone, bone.LocalPosition.Value, bone.LocalRotation.Value));
        return ik.ApplyRestPose() ? held : null;
    }

    private static void PutBack(List<(Slot Bone, float3 Position, floatQ Rotation)>? held)
    {
        if (held == null)
            return;
        foreach (var (bone, position, rotation) in held)
        {
            if (bone.IsDestroyed)
                continue;
            bone.LocalPosition.SetValueSilently(position, change: true);
            bone.LocalRotation.SetValueSilently(rotation, change: true);
        }
    }

    // DROPPED ON A BODY
    private Grabbable? _carrier;

    private void WatchDrop()
    {
        UnwatchDrop();
        var clothing = Clothing.Target;
        if (clothing == null || clothing.IsDestroyed)
            return;
        var carrier = OwnParts.Above<Grabbable>(clothing);
        // the hand that carries a whole avatar is not dropping a garment on anyone
        if (carrier == null || carrier.IsDestroyed || OwnParts.Component<AvatarForm>(carrier.Slot) != null)
            return;
        _carrier = carrier;
        carrier.OnLocalReleased += Dropped;
    }

    private void UnwatchDrop()
    {
        if (_carrier != null)
            _carrier.OnLocalReleased -= Dropped;
        _carrier = null;
    }

    private void Dropped(IGrabbable _)
    {
        if (!LinkOnDrop.Value || IsDestroyed || !Enabled.Value)
            return;
        // runs after the release has put the garment down
        RunSynchronously(() => LinkDropped());
    }

    // only unworn garments within half the body's hip height can link; nearest body wins - xlinka
    internal bool LinkDropped()
    {
        var clothing = Clothing.Target;
        if (clothing == null || clothing.IsDestroyed || LinkedBones.Value > 0 || OwnParts.Above<AvatarForm>(clothing) != null)
            return false;
        var world = World;
        if (world?.RootSlot == null)
            return false;
        var hips = GarmentHips(clothing);
        Slot? best = null;
        float bestDistance = float.MaxValue;
        foreach (var form in world.RootSlot.GetComponentsInChildren<AvatarForm>())
        {
            if (form.IsDestroyed || form.Slot.IsDescendantOf(clothing))
                continue;
            var bodyHips = OwnParts.Component<HumanoidRig>(form.Slot)?.TryGetBone(BodyNode.Hips);
            if (bodyHips == null)
                continue;
            float height = float3.Dot(bodyHips.GlobalPosition - form.Slot.GlobalPosition, form.Slot.GlobalRotation * float3.Up);
            float distance = float3.Distance(hips, bodyHips.GlobalPosition);
            if (height > 0f && distance <= 0.5f * height && distance < bestDistance)
            {
                best = form.Slot;
                bestDistance = distance;
            }
        }
        if (best == null)
            return false;
        var was = Avatar.Target;
        Avatar.Target = best;
        Link();
        if (LinkedBones.Value > 0 || clothing.IsDescendantOf(best))
            return true;
        Avatar.Target = was;
        return false;
    }

    private float3 GarmentHips(Slot clothing)
    {
        foreach (var slot in OwnParts.Descendants(clothing))
        {
            if (ArmatureLinkNames.Key(slot.SlotName.Value, NamePrefix.Value, NameSuffix.Value) is "hips" or "hip" or "pelvis")
                return slot.GlobalPosition;
        }
        return clothing.GlobalPosition;
    }

    // MATHS
    // best turn taking the garments offsets onto the bodys, the eigenvector of the largest eigenvalue of the 4x4
    // built from their cross sums, unit quaternion fit, found by Jacobi sweeps. guess only breaks a tie
    private static floatQ FitTurn(List<(float3 Garment, float3 Body)> offsets, floatQ guess)
    {
        double sxx = 0, sxy = 0, sxz = 0, syx = 0, syy = 0, syz = 0, szx = 0, szy = 0, szz = 0;
        foreach (var (a, b) in offsets)
        {
            sxx += a.x * (double)b.x; sxy += a.x * (double)b.y; sxz += a.x * (double)b.z;
            syx += a.y * (double)b.x; syy += a.y * (double)b.y; syz += a.y * (double)b.z;
            szx += a.z * (double)b.x; szy += a.z * (double)b.y; szz += a.z * (double)b.z;
        }
        var n = new double[4, 4]
        {
            { sxx + syy + szz, syz - szy, szx - sxz, sxy - syx },
            { syz - szy, sxx - syy - szz, sxy + syx, szx + sxz },
            { szx - sxz, sxy + syx, -sxx + syy - szz, syz + szy },
            { sxy - syx, szx + sxz, syz + szy, -sxx - syy + szz },
        };
        var v = new double[4, 4] { { 1, 0, 0, 0 }, { 0, 1, 0, 0 }, { 0, 0, 1, 0 }, { 0, 0, 0, 1 } };
        for (int sweep = 0; sweep < 64; sweep++)
        {
            double off = 0;
            for (int p = 0; p < 4; p++)
                for (int q = p + 1; q < 4; q++)
                    off += n[p, q] * n[p, q];
            if (off < 1e-24)
                break;
            for (int p = 0; p < 4; p++)
            {
                for (int q = p + 1; q < 4; q++)
                {
                    if (global::System.Math.Abs(n[p, q]) < 1e-300)
                        continue;
                    double theta = (n[q, q] - n[p, p]) / (2 * n[p, q]);
                    double t = (theta >= 0 ? 1 : -1) / (global::System.Math.Abs(theta) + global::System.Math.Sqrt(theta * theta + 1));
                    double c = 1 / global::System.Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < 4; k++)
                    {
                        double kp = n[k, p], kq = n[k, q];
                        n[k, p] = c * kp - s * kq;
                        n[k, q] = s * kp + c * kq;
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        double pk = n[p, k], qk = n[q, k];
                        n[p, k] = c * pk - s * qk;
                        n[q, k] = s * pk + c * qk;
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        double kp = v[k, p], kq = v[k, q];
                        v[k, p] = c * kp - s * kq;
                        v[k, q] = s * kp + c * kq;
                    }
                }
            }
        }
        int best = 0;
        for (int i = 1; i < 4; i++)
        {
            if (n[i, i] > n[best, best])
                best = i;
        }
        var turn = new floatQ((float)v[1, best], (float)v[2, best], (float)v[3, best], (float)v[0, best]);
        if (turn.LengthSquared < 1e-12f)
            return guess;
        if (floatQ.Dot(turn, guess) < 0f)
            turn = new floatQ(-turn.x, -turn.y, -turn.z, -turn.w);
        return turn.Normalized;
    }

    private static floatQ FromTo(float3 from, float3 to)
    {
        from = from.Normalized;
        to = to.Normalized;
        float d = float3.Dot(from, to);
        if (d > 0.9999999f)
            return floatQ.Identity;
        if (d < -0.9999999f)
        {
            var axis = float3.Cross(float3.Right, from);
            if (axis.LengthSquared < 1e-6f)
                axis = float3.Cross(float3.Up, from);
            return floatQ.AxisAngle(axis.Normalized, MathF.PI);
        }
        var cross = float3.Cross(from, to);
        return new floatQ(cross.x, cross.y, cross.z, 1f + d).Normalized;
    }

    private static float TurnDegrees(floatQ q)
    {
        float w = MathF.Min(1f, MathF.Abs(q.Normalized.w));
        return 2f * MathF.Acos(w) * (180f / MathF.PI);
    }

    private static float3 Divide(float3 a, float3 b)
        => new(a.x / (b.x == 0f ? 1f : b.x), a.y / (b.y == 0f ? 1f : b.y), a.z / (b.z == 0f ? 1f : b.z));
}
