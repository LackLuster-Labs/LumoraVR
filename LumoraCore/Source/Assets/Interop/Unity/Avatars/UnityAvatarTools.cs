// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private sealed partial class FeatureBuilder
    {
        private UnityModelMeta? _meta;

        public void Arrange(UnityModelMeta meta, bool asAvatar, UnityVrcPlan? plan)
        {
            _meta = meta;
            var tools = UnityBuildTools.Of(_candidate);
            if (!tools.Any)
                return;
            UploadTime(tools, plan);
            if (asAvatar)
                ModularArrange(tools);
        }

        public void BuildTools(UnityVrcPlan? plan)
        {
            FinishOffStates();
            var tools = UnityBuildTools.Of(_candidate);
            Icons(plan, tools);
            if (!tools.Any)
                return;
            ShapeLinks(tools);
            ModularSwitches(tools);
            FirstPerson(tools);
            HeadChops(tools);
            foreach (var part in tools.GlobalColliders)
                GlobalCollider(part.Doc, part.Node);
            if (_shapeLinks > 0)
                _result.Notes.Add($"{_shapeLinks} mesh{(_shapeLinks == 1 ? "" : "es")} follow the body's shapes.");
        }

        // humanoid bone by the package's bone number
        private Slot? HumanBone(int index) => _candidate.WearOn is { } wearer ? WearHuman(wearer, index)
            : _meta?.HumanBone(index) is { } name ? _nodes.ByName(name) : null;

        // constraint retarget, the constraint on this object holds the avatars own bone instead
        private Slot? RetargetBone(UnityNodeRef node)
        {
            foreach (var part in UnityBuildTools.Of(_candidate).Retargets)
                if (ReferenceEquals(part.Node, node) && part.Data?["bone"]?.Int(-1) is int bone and >= 0)
                    return HumanBone(bone);
            return null;
        }

        // head things the wearer still sees. the head is collapsed in first person and everything under it goes too,
        // so these move next to the head and follow it from there
        private void FirstPerson(UnityBuildTools.Parts tools)
        {
            var nodes = tools.FirstPerson.Select(p => p.Node)
                .Concat(tools.ModularAvatar.Where(m => m.Kind == UnityBuildTools.Ma.VisibleHeadAccessory).Select(m => m.Part.Node));
            var head = HumanBone(10);
            int kept = 0;
            foreach (var node in nodes)
            {
                var slot = _nodes.Resolve(node);
                if (slot == null || head == null || head.Parent == null || !slot.IsDescendantOf(head) || ReferenceEquals(slot, head))
                    continue;
                var holder = head.Parent.AddSlot("Seen in First Person");
                var follow = holder.AttachComponent<TransformConstraint>();
                follow.Kind.Value = ConstraintKind.Parent;
                follow.AddSource(head);
                holder.GlobalPosition = head.GlobalPosition;
                holder.GlobalRotation = head.GlobalRotation;
                slot.SetParent(holder, preserveGlobalTransform: true);
                kept++;
            }
            if (kept > 0)
                _result.Notes.Add($"{kept} object{(kept == 1 ? "" : "s")} on the head stay visible to the wearer.");
        }

        // first person cuts, a bone shrunk to nothing is hidden from the wearer's own view. one with a kept bone further
        // down stays whole, hiding it would take the kept part with it, and a part shrink has no match so it stays too
        // - xlinka
        private void HeadChops(UnityBuildTools.Parts tools)
        {
            foreach (var part in tools.HeadChops)
            {
                if (part.Doc["targetBones"] is not UnitySeq bones)
                    continue;
                float global = part.Doc["globalScaleFactor"]?.Float(1f) ?? 1f;
                var cuts = new List<(Slot Bone, float Scale)>();
                foreach (var item in bones.Items)
                {
                    long id = item["transform"]?.Ref.FileId ?? 0;
                    var node = id != 0 ? _candidate.ResolveTransform(id) ?? _candidate.ResolveObject(id) : null;
                    if (node != null && _nodes.Resolve(node) is { } bone)
                        cuts.Add((bone, (item["scaleFactor"]?.Float(1f) ?? 1f) * global));
                }
                foreach (var (bone, scale) in cuts)
                {
                    if (scale > 0.01f || cuts.Any(c => c.Scale > 0.01f && c.Bone.IsDescendantOf(bone)))
                        continue;
                    if (bone.GetComponents<LocalViewOverride>().Any(v => v.HidesFromOwnView))
                        continue;
                    bone.AttachComponent<LocalViewOverride>().HideFromOwnView();
                }
            }
        }
    }
}
