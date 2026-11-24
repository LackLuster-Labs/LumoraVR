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

        text.AppendLine();
        text.AppendLine("Avatar.RigReport.Bones".AsLocale("Every bone, and what it was taken for (- is not used):").Resolve());
        var bones = new HashSet<Slot>();
        if (skeleton != null)
        {
            foreach (var bone in skeleton.BoneSlots)
                if (bone != null && !bone.IsDestroyed)
                    bones.Add(bone);
        }
        var top = skeleton?.RootBone.Target?.Parent ?? rig.Slot;
        int written = 0;
        if (top != null)
            Walk(top, 0);
        if (written >= MaxBones)
            text.AppendLine("Avatar.RigReport.Cut".AsLocale("(and more, cut at {0} bones)", MaxBones).Resolve());
        return text.ToString();

        void Walk(Slot slot, int depth)
        {
            foreach (var child in slot.Children)
            {
                if (written >= MaxBones)
                    return;
                int next = depth;
                if (bones.Count == 0 || bones.Contains(child))
                {
                    var keyed = rig.GetBoneType(child);
                    var read = HumanoidRig.ClassifyBoneName(child.SlotName.Value, out bool guess);
                    text.Append(' ', 2 + depth * 2).Append(child.SlotName.Value).Append("  ");
                    if (keyed != BodyNode.NONE)
                        text.Append(keyed);
                    else
                        text.Append('-');
                    if (read != BodyNode.NONE && read != keyed)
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
                Import.UniversalImporter.SpawnTextSheet(world, new Uri(uri), name, bytes.Length, 0, at, Facing(world, at));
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
