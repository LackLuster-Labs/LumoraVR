// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Utility;
using Lumora.Core.Input;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets.Interop.Unity;

// clothing going on an avatar someone already has. whatever the package aimed at its own base avatar is looked up on
// this one instead, by humanoid bone or by the path from the avatar root -xlinka
public static partial class UnityAvatarBuilder
{
    internal static Slot? WearHuman(Slot avatar, int index)
    {
        if (UnityModelMeta.HumanBoneLabel(index) is not { } label || !Enum.TryParse<BodyNode>(label, out var node))
            return null;
        var rig = OwnParts.Component<HumanoidRig>(avatar) ?? avatar.GetComponentInChildren<HumanoidRig>();
        return rig?.TryGetBone(node);
    }

    // a path the package wrote from its own avatar's root. our imports put wrapper slots like RootNode between, so the
    // names only have to come in order on the way up, the shallowest match wins
    internal static Slot? WearPath(Slot avatar, string path)
    {
        var names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
            return avatar;
        Slot? best = null;
        int bestDepth = int.MaxValue;
        foreach (var slot in avatar.GetDescendants(includeSelf: false))
        {
            if (slot.SlotName.Value != names[^1])
                continue;
            int want = names.Length - 2, depth = 0;
            for (var up = slot.Parent; up != null && !ReferenceEquals(up, avatar); up = up.Parent)
            {
                depth++;
                if (want >= 0 && up.SlotName.Value == names[want])
                    want--;
            }
            if (want < 0 && depth < bestDepth)
            {
                best = slot;
                bestDepth = depth;
            }
        }
        return best;
    }

    // a garment link onto the avatar it goes on, done by the link component so a worn body links on its rest pose
    private static string? WearLink(UnityImportCandidate candidate, UnityComponentRef link, NodeIndex nodes, UnityModelMeta meta, UnityImportResult result)
    {
        var data = link.Data;
        string owner = link.Node.Name;
        var wearer = candidate.WearOn!;
        if (data == null)
            return UnityImportLocale.LinkNotApplied(owner).Resolve();
        long propId = data["propBone"]?.Ref.FileId ?? 0;
        var propRef = propId != 0 ? candidate.ResolveObject(propId) : link.Node;
        var prop = propRef != null ? nodes.Resolve(propRef) : null;
        if (prop == null)
            return UnityImportLocale.LinkNoProp(owner, propRef?.Name is { Length: > 0 } name ? name : owner).Resolve();
        var target = WearTarget(candidate, data, wearer);
        if (target == null)
            return UnityImportLocale.LinkNoTarget(owner, LinkTargetName(candidate, data, meta)).Resolve();
        var settings = ReadLinkSettings(data, externalSkinReference: true);
        var linker = prop.AttachComponent<ArmatureLink>();
        linker.Avatar.Target = target;
        linker.Clothing.Target = prop;
        linker.Align.Value = false;
        linker.LinkOnDrop.Value = false;
        linker.KeepOffsets.Value = settings.Position ? ArmatureLinkOffsets.No : ArmatureLinkOffsets.Yes;
        linker.NameSuffix.Value = data["removeBoneSuffix"]?.Text ?? "";
        LinkAndRecord(linker, nodes);
        result.LinkBonesMatched += linker.LinkedBones.Value;
        return linker.LinkedBones.Value > 0 ? null : UnityImportLocale.LinkNoMatch(owner, target.SlotName.Value ?? "").Resolve();
    }

    private static Slot? WearTarget(UnityImportCandidate candidate, UnityNode data, Slot wearer)
    {
        if (LinkVersion(data) < 6)
        {
            var path = data["bonePathOnAvatar"]?.Text;
            if (!string.IsNullOrWhiteSpace(path))
                return WearPath(wearer, path);
            return WearHuman(wearer, data["boneOnAvatar"]?.Int() ?? 0);
        }
        if (data["linkTo"] is not UnitySeq targets)
            return WearHuman(wearer, 0);
        foreach (var item in targets.Items)
        {
            var offset = item["offset"]?.Text ?? "";
            Slot? at;
            if ((item["useObj"]?.Int() ?? 0) != 0)
                continue;
            if ((item["useBone"]?.Int(1) ?? 1) != 0)
                at = WearHuman(wearer, item["bone"]?.Int() ?? 0);
            else
            {
                at = offset.Length > 0 ? WearPath(wearer, offset) : wearer;
                offset = "";
            }
            if (at != null && offset.Length > 0)
                at = Descend(at, offset);
            if (at != null)
                return at;
        }
        return null;
    }

    // a garment that brought no link of its own links by bone names, lined up by the hips, before the copy bones fold
    private static void WearByNames(UnityImportCandidate candidate, Slot model, NodeIndex nodes, UnityImportResult result)
    {
        var wearer = candidate.WearOn!;
        if (candidate.Links.Count > 0 || UnityBuildTools.Of(candidate).ModularAvatar.Any(m => m.Kind == UnityBuildTools.Ma.MergeArmature))
            return;
        var linker = model.AttachComponent<ArmatureLink>();
        linker.Avatar.Target = wearer;
        linker.Clothing.Target = model;
        linker.LinkOnDrop.Value = false;
        LinkAndRecord(linker, nodes);
        result.LinkBonesMatched += linker.LinkedBones.Value;
        if (linker.LinkedBones.Value > 0)
            result.Links++;
        else
            result.LinkWarnings.Add(UnityImportLocale.LinkNoMatch(model.SlotName.Value ?? "", wearer.SlotName.Value ?? "").Resolve());
    }

    // after the build. shape links it brought find the body mesh, every piece gets a switch in the wearer's menu and
    // the whole thing moves in under the avatar
    private static void Worn(UnityImportCandidate candidate, Slot model, Assembly? assembly, UnityImportResult result)
    {
        var wearer = candidate.WearOn!;
        try
        {
            foreach (var shapes in model.GetComponentsInChildren<BlendShapeLink>())
                if (shapes.FindSource(wearer, model) is { } mesh)
                    shapes.Source.Target = mesh;
            if (!ReferenceEquals(model.Parent, wearer))
                model.SetParent(wearer, preserveGlobalTransform: true);
            foreach (var driver in OwnParts.Components<BlendShapeSwitchDriver>(wearer))
                driver.Rescan();
            foreach (var driver in OwnParts.Components<BlendShapeCurveDriver>(wearer))
                driver.Rescan();
            UnityOutfit.Note(result, WornOutfit(candidate, model, wearer, assembly));
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityPackage: '{candidate.Name}' could not be put on '{wearer.SlotName.Value}': {ex.Message}");
        }
    }

    internal static string WornFolder(UnityImportCandidate candidate) => UnityOutfit.Folder + "/" + UnityOutfit.SetName(candidate.Name);

    private static UnityOutfit WornOutfit(UnityImportCandidate candidate, Slot model, Slot wearer, Assembly? assembly)
    {
        string folder = WornFolder(candidate);
        var outfit = new UnityOutfit { Avatar = wearer, Set = UnityOutfit.SetName(candidate.Name) };
        var menu = UnityOutfit.MenuOf(wearer);
        var own = menu.GetComponentsInChildren<AvatarToggle>().Where(t => t.Path.Value.StartsWith(folder + "/", StringComparison.Ordinal)).ToList();
        var byState = new Dictionary<object, AvatarToggle>(ReferenceEqualityComparer.Instance);
        foreach (var toggle in own)
            byState.TryAdd(toggle.State, toggle.Holder);
        var switched = new Dictionary<Slot, (AvatarToggle Toggle, bool OnShows)>();
        foreach (var driver in menu.GetComponentsInChildren<ValueSwitchDriver<bool>>())
            for (int d = 0; d < driver.Drives.Count; d++)
            {
                if (driver.Drives[d]?.Field is not { } field)
                    continue;
                var slot = model.GetDescendants(includeSelf: false).FirstOrDefault(s => ReferenceEquals(s.ActiveSelf, field));
                if (slot == null)
                    continue;
                for (int i = 0; i < driver.Switches.Count; i++)
                    if (driver.Switches[i] is { } on && byState.TryGetValue(on, out var toggle))
                        switched.TryAdd(slot, (toggle, i < driver.SwitchValues.Count ? driver.SwitchValues[i] : driver.OnValue.Value));
            }

        var body = UnityOutfit.BodySkeleton(wearer);
        var bodyBones = new HashSet<Slot>(body?.BoneSlots.Where(b => b != null).Select(b => b!) ?? Enumerable.Empty<Slot>());
        var shapes = new ShapeNames(candidate, assembly);
        var bodyMeshes = wearer.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => !r.Slot.IsDescendantOf(model)).ToList();
        var renderers = model.GetComponentsInChildren<SkinnedMeshRenderer>().Cast<Component>().Concat(model.GetComponentsInChildren<MeshRenderer>()).ToList();
        var pieceNames = new HashSet<string>(renderers.OfType<SkinnedMeshRenderer>().SelectMany(r => shapes.Of(r.Slot)), StringComparer.Ordinal);
        outfit.Body = bodyMeshes.OrderByDescending(r => Enumerable.Range(0, r.BlendShapeCount).Count(i => pieceNames.Contains(r.BlendShapeName(i)))).FirstOrDefault();
        var bodyShapes = new HashSet<string>(StringComparer.Ordinal);
        if (outfit.Body != null)
            for (int i = 0; i < outfit.Body.BlendShapeCount; i++)
                if (!IsDivider(outfit.Body.BlendShapeName(i)))
                    bodyShapes.Add(outfit.Body.BlendShapeName(i));
        var links = model.GetComponentsInChildren<BlendShapeLink>().ToList();
        var drivers = wearer.GetComponentsInChildren<BlendShapeSwitchDriver>().ToList();
        var curves = wearer.GetComponentsInChildren<BlendShapeCurveDriver>().ToList();

        var done = new HashSet<Slot>();
        foreach (var renderer in renderers)
        {
            var at = renderer.Slot;
            var holder = at;
            for (var up = at; up != null && !ReferenceEquals(up, model); up = up.Parent)
                if (switched.ContainsKey(up))
                {
                    holder = up;
                    break;
                }
            if (!done.Add(holder))
                continue;
            var piece = new UnityOutfitPiece { Slot = holder, Name = holder.SlotName.Value ?? "", Mesh = renderer as SkinnedMeshRenderer, Folder = folder };
            if (switched.TryGetValue(holder, out var hit))
            {
                piece.Switch = hit.Toggle;
                piece.OnHides = !hit.OnShows;
            }
            else
            {
                piece.Switch = UnityOutfit.NewSwitch(menu, folder + "/" + piece.Name, holder);
            }
            if (piece.Mesh is { } mesh)
            {
                // a bone folded into the body's, or a copy hanging right under its body twin, is on the body. the rest
                // that hang off the body are the garment's own riding along
                foreach (var bone in UnityOutfit.BonesOf(mesh))
                {
                    var key = ArmatureLinkNames.Key(bone.SlotName.Value);
                    if (bodyBones.Contains(bone) || bone.Parent is { } up && bodyBones.Contains(up) && key.Length > 0 && key == ArmatureLinkNames.Key(up.SlotName.Value))
                        piece.OnBody++;
                    else if (!bone.IsDescendantOf(model) && bone.IsDescendantOf(wearer))
                        piece.Riders.Add(bone.SlotName.Value ?? "");
                }
                foreach (var name in shapes.Of(mesh.Slot).Where(n => !IsDivider(n)).Distinct())
                {
                    if (!bodyShapes.Contains(name))
                        piece.Own.Add(name);
                    else if (Driven(mesh, name, drivers, curves))
                        piece.Moved.Add(name);
                    else if (LinkedFromBody(mesh, name, links))
                        piece.Linked.Add(name);
                    else
                        piece.Loose.Add(name);
                }
                foreach (var link in links.Where(l => ReferenceEquals(l.Target.Target, mesh) && l.Source.Target == null))
                    for (int i = 0; i < link.SourceShapes.Count; i++)
                        piece.Missing.Add(link.SourceShapes[i]);
            }
            outfit.Pieces.Add(piece);
        }
        return outfit;
    }

    private sealed partial class FeatureBuilder
    {
        // the wearer's own menu for clothing that goes on someone, else one on this model
        private Slot MenuHome()
        {
            if (_candidate.WearOn is { } wearer)
                return UnityOutfit.MenuOf(wearer);
            var menu = _model.AddSlot("Avatar Menu");
            menu.AttachComponent<AvatarMenu>();
            return menu;
        }

        private string WornPath(string path) => _candidate.WearOn == null ? path
            : WornFolder(_candidate) + (string.IsNullOrEmpty(path) ? "" : "/" + path);
    }
}
