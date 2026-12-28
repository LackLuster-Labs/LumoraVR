// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

public static class RigReport
{
    private const int MaxBones = 600;

    public static string Describe(HumanoidRig rig, SkeletonBuilder? skeleton, string modelName)
    {
        var text = new StringBuilder();
        var missing = new List<BodyNode>();
        rig.GetMissingBipedBones(missing);
        text.AppendLine(missing.Count == 0
            ? "Avatar.RigReport.Rigged".AsLocale("{0} reads as a body.", modelName).Resolve()
            : "Avatar.RigReport.NotRigged".AsLocale("{0} has bones but does not read as a body, so it got no IK.", modelName).Resolve());
        if (missing.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Avatar.RigReport.Missing".AsLocale("Body bones not found:").Resolve());
            foreach (var node in missing)
                text.Append("  ").AppendLine(node.ToString());
        }

        AddLeftOut(text, skeleton, static name => HumanoidRig.IsExcludedFromIK(name));
        AddBones(text, skeleton, rig.Slot, bone => rig.GetBoneType(bone) is var node && node != BodyNode.NONE ? node.ToString() : null,
            static name => HumanoidRig.ClassifyBoneName(name, out bool guess) is var node && node != BodyNode.NONE ? (node.ToString(), guess) : (null, false));
        return text.ToString();
    }

    public static string DescribeFourLegs(QuadrupedRig rig, SkeletonBuilder? skeleton, string modelName)
    {
        var text = new StringBuilder();
        bool joined = IK.QuadrupedIKSolver.HasSpine(rig);
        text.AppendLine(rig.IsQuadruped && joined
            ? "Avatar.RigReport.FourLegs".AsLocale("{0} reads as an animal on four legs.", modelName).Resolve()
            : "Avatar.RigReport.NotFourLegs".AsLocale("{0} does not read as four legs yet. Anything missing is marked below.", modelName).Resolve());
        text.AppendLine();
        text.AppendLine("Avatar.RigReport.Took".AsLocale("The bone each part took:").Resolve());
        string missing = "Avatar.RigReport.None".AsLocale("missing").Resolve();

        void Line(LocaleText part, string bones, bool needed)
        {
            if (bones.Length == 0 && !needed)
                return;
            text.Append("  ").Append(part.Resolve()).Append(": ").AppendLine(bones.Length == 0 ? missing : bones);
        }

        string Bones(QuadNode from, QuadNode to)
        {
            var names = new List<string>();
            for (var node = from; node <= to; node++)
            {
                if (rig.TryGetBone(node) is { IsDestroyed: false } bone)
                    names.Add(bone.SlotName.Value);
            }
            return string.Join(" > ", names);
        }

        Line("Avatar.RigReport.Part.Hips".AsLocale("Hips"), Bones(QuadNode.Pelvis, QuadNode.Pelvis), true);
        Line("Avatar.RigReport.Part.Spine".AsLocale("Spine"), Bones(QuadNode.Spine0, QuadNode.Spine3), false);
        Line("Avatar.RigReport.Part.Chest".AsLocale("Chest (carries the front legs)"), Bones(QuadNode.Chest, QuadNode.Chest), true);
        Line("Avatar.RigReport.Part.Neck".AsLocale("Neck"), NeckBones(rig), true);
        Line("Avatar.RigReport.Part.Head".AsLocale("Head"), Bones(QuadNode.Head, QuadNode.Head), true);
        Line("Avatar.RigReport.Part.Jaw".AsLocale("Jaw"), Bones(QuadNode.Jaw, QuadNode.Jaw), false);
        var legs = new[]
        {
            "Avatar.RigReport.Part.FrontLeft".AsLocale("Front left leg"), "Avatar.RigReport.Part.FrontRight".AsLocale("Front right leg"),
            "Avatar.RigReport.Part.RearLeft".AsLocale("Rear left leg"), "Avatar.RigReport.Part.RearRight".AsLocale("Rear right leg"),
        };
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var limb = (QuadLimbId)i;
            string chain = Bones(QuadLimb.Segment(limb, QuadLimb.SegScapula), QuadLimb.Segment(limb, QuadLimb.SegToe));
            var lacks = new List<string>();
            if (rig.TryGetLimbBone(limb, QuadLimb.SegUpper) == null)
                lacks.Add("Avatar.RigReport.Need.Upper".AsLocale("upper leg").Resolve());
            if (rig.TryGetLimbBone(limb, QuadLimb.SegLower) == null)
                lacks.Add("Avatar.RigReport.Need.Lower".AsLocale("lower leg").Resolve());
            if (rig.TryGetLimbBone(limb, QuadLimb.SegPaw) == null)
                lacks.Add("Avatar.RigReport.Need.Foot".AsLocale("foot").Resolve());
            if (lacks.Count > 0 && chain.Length > 0)
                chain += "   (" + missing + ": " + string.Join(", ", lacks) + ")";
            Line(legs[i], chain, true);
        }
        Line("Avatar.RigReport.Part.Tail".AsLocale("Tail"), Bones(QuadNode.Tail0, QuadNode.Tail7), false);
        if (rig.IsQuadruped && !joined)
        {
            text.AppendLine();
            text.AppendLine("Avatar.RigReport.NoBack".AsLocale("The hips and the chest have to share one chain of bones: one carrying the other, or both hanging off one body bone.").Resolve());
        }

        AddLeftOut(text, skeleton, null, rig);
        text.AppendLine();
        text.AppendLine("Avatar.RigReport.Names".AsLocale(DefaultNames).Resolve());

        var keyed = new Dictionary<Slot, QuadNode>();
        foreach (var node in rig.Bones.Keys)
        {
            if (rig.TryGetBone(node) is { IsDestroyed: false } bone)
                keyed[bone] = node;
        }
        AddBones(text, skeleton, rig.Slot, bone => keyed.TryGetValue(bone, out var node) ? node.ToString() : null,
            static name => QuadrupedRig.ClassifyBoneName(name, out bool guess) is var node && node != QuadNode.NONE ? (node.ToString(), guess) : (null, false));
        return text.ToString();
    }

    private const string DefaultNames =
        "The words it looks for in a bone's name:\n  Hips: hips, pelvis, croup, sacrum\n  Spine: spine, back, lumbar\n  Chest: chest, ribcage, withers\n  Neck: neck\n  Head: head, skull\n  Jaw: jaw, mandible, chin\n  Tail: tail\n  Which legs: front or fore, rear or hind, and a side (.L, _R, Left, Right)\n  Shoulder: shoulder, scapula, clavicle\n  Upper leg: leg, thigh, upperleg, humerus, femur\n  Lower leg: knee, shin, calf, forearm, elbow, hock\n  Foot: foot, hoof, paw, ankle, wrist\n  Toes: toe, digit\nThe chest and the spine also go by where the legs join, so an odd name there does no harm.";

    // every bone the neck solve bends, not only the ones named neck
    private static string NeckBones(QuadrupedRig rig)
    {
        if (rig.TryGetBone(QuadNode.Head) is not { IsDestroyed: false } head)
            return string.Empty;
        var body = new HashSet<Slot>();
        for (var at = rig.TryGetBone(QuadNode.Chest) ?? rig.TryGetBone(QuadNode.Pelvis); at != null && at != rig.Slot; at = at.Parent)
            body.Add(at);
        var names = new List<string>();
        for (var at = head.Parent; at != null && at != rig.Slot && !body.Contains(at); at = at.Parent)
        {
            if (!rig.LeavesOut(at))
                names.Insert(0, at.SlotName.Value);
        }
        return string.Join(" > ", names);
    }

    private static void AddLeftOut(StringBuilder text, SkeletonBuilder? skeleton, Func<string, bool>? tagged, QuadrupedRig? animal = null)
    {
        var names = new List<string>();
        if (skeleton != null)
        {
            for (int i = 0; i < skeleton.BoneCount; i++)
            {
                if (skeleton.BoneSlots[i] is { IsDestroyed: false } bone
                    && (animal != null ? animal.LeavesOut(bone) : tagged!(skeleton.BoneNames[i])))
                    names.Add(bone.SlotName.Value);
            }
        }
        text.AppendLine();
        text.AppendLine("Avatar.RigReport.NoIk".AsLocale("Put <NOIK> in a bone's name to keep the setup off it, the bone then just rides along.").Resolve());
        if (names.Count > 0)
            text.Append("  ").Append("Avatar.RigReport.LeftOut".AsLocale("Left alone for that:").Resolve()).Append(' ').AppendLine(string.Join(", ", names));
    }

    private static void AddBones(StringBuilder text, SkeletonBuilder? skeleton, Slot? fallback, Func<Slot, string?> taken,
        Func<string, (string? Node, bool Guess)> reads)
    {
        text.AppendLine();
        text.AppendLine("Avatar.RigReport.Bones".AsLocale("Every bone, and what it was taken for (- is not used):").Resolve());
        var bones = new HashSet<Slot>();
        if (skeleton != null)
        {
            foreach (var bone in skeleton.BoneSlots)
                if (bone != null && !bone.IsDestroyed)
                    bones.Add(bone);
        }
        var top = skeleton?.RootBone.Target?.Parent ?? fallback;
        int written = 0;
        if (top != null)
            Walk(top, 0);
        if (written >= MaxBones)
            text.AppendLine("Avatar.RigReport.Cut".AsLocale("(and more, cut at {0} bones)", MaxBones).Resolve());

        void Walk(Slot slot, int depth)
        {
            foreach (var child in slot.Children)
            {
                if (written >= MaxBones)
                    return;
                int next = depth;
                if (bones.Count == 0 || bones.Contains(child))
                {
                    var keyed = taken(child);
                    var (read, guess) = reads(child.SlotName.Value);
                    text.Append(' ', 2 + depth * 2).Append(child.SlotName.Value).Append("  ").Append(keyed ?? "-");
                    if (read != null && read != keyed)
                        text.Append("   (").Append("Avatar.RigReport.Read".AsLocale("name reads {0}", read + (guess ? "?" : "")).Resolve()).Append(')');
                    text.AppendLine();
                    written++;
                    next = depth + 1;
                }
                Walk(child, next);
            }
        }
    }

    // runs on the calling machine, text goes to its own store and spawns as a sheet facing its local user
    public static async void Spawn(World world, string modelName, string text, float3 at)
    {
        try
        {
            var db = Engine.Current?.LocalDB;
            if (world == null || world.IsDestroyed || db == null)
            {
                LumoraLogger.Log(text);
                return;
            }
            var bytes = Encoding.UTF8.GetBytes(text);
            string uri = await db.SaveAssetAsync(bytes, ".txt").ConfigureAwait(false);
            string name = "Avatar.RigReport.FileName".AsLocale("{0} rig report.txt", modelName).Resolve();
            world.RunSynchronously(() =>
            {
                if (world.IsDestroyed)
                    return;
                Import.ImportDispatcher.SpawnTextSheet(world, new Uri(uri), name, bytes.Length, 0, at, Facing(world, at));
            });
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"RigReport: could not put up the report: {ex.Message}");
            LumoraLogger.Log(text);
        }
    }

    private static floatQ Facing(World world, float3 at)
    {
        var head = world.LocalUser?.Root?.HeadSlot;
        if (head == null)
            return floatQ.Identity;
        var toHead = head.GlobalPosition - at;
        toHead.y = 0f;
        return toHead.LengthSquared > 1e-6f ? floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toHead.x, toHead.z)) : floatQ.Identity;
    }
}
