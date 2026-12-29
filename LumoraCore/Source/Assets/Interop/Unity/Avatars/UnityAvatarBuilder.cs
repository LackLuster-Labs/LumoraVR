// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Import;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// mirror X for positions and Y Z for rotations and divide local lengths by root scale
// bone chain elasticity scales by 60 squared, gravity and force also scale by the import scale - xlinka
public static partial class UnityAvatarBuilder
{
    // links before constraints and switches, so what they move is already in place
    public static void Apply(UnityImportCandidate candidate, Slot model, Slot? nodeRoot, UnityModelMeta meta, UnityImportResult result,
        bool asAvatar = true, Func<string, MaterialProvider?>? materialFor = null, UnityVrcPlan? vrc = null,
        Func<string, UnityAnimationClip?>? clipFor = null, LocalDB? localDB = null, Uri? animatorUri = null, Assembly? assembly = null)
    {
        float unit = assembly?.Unit ?? MathF.Abs(model.LocalScale.Value.x);
        if (unit < 1e-6f)
            unit = 1f;
        var nodes = assembly?.Nodes ?? new NodeIndex(nodeRoot, meta, 1f / unit, candidate.NodesByPath);
        MoveRehungNodes(candidate, nodes);
        if (assembly == null)
            ApplyPoseOverrides(candidate, nodes, unit);
        // clothing for an avatar brings its chains, links and switches like an avatar does, onto the one it goes on
        bool wear = !asAvatar && candidate.WearOn != null;
        if (asAvatar || wear)
            ApplyAvatar(candidate, model, nodes, meta, result, unit);
        if (asAvatar) ApplyFace(candidate, model, nodes, assembly, result, vrc);
        var features = new FeatureBuilder(candidate, model, nodes, unit, result, materialFor, clipFor, localDB);
        features.Arrange(meta, asAvatar || wear, vrc);
        features.Constraints();
        features.RigSolvers();
        features.Audio();
        if (asAvatar)
        {
            // zones before the menu, so a switch that toggles contacts finds them
            features.ContactZones();
            bool live = features.LiveAnimator(vrc, animatorUri);
            if (!live)
            {
                features.Menu(vrc);
                features.Contacts(vrc);
            }
            features.Sliders(vrc, live);
            features.Toggles();
            features.Gestures();
            features.BuildTools(vrc);
            features.Seats(vrc);
            features.BodyAnimators(vrc, meta);
            features.SliderInputs();
            features.Sockets();
            features.ContactInputs();
        }
        else if (wear)
        {
            features.Toggles();
            features.BuildTools(null);
            WearByNames(candidate, model, nodes, result);
        }
        features.DropIdleConstraints();
        features.Finish();
        // last, once nothing else hangs off a copy bone or looks one up
        FoldLinkedBones(model, nodes, result);
        ValidateSkinMerges(model, result);
        features.RigRests();
        if (asAvatar)
        {
            DropEmptyAdded(model, nodes);
            AvatarCalibration.ListHeadMeshes(model);
            NoteOutfit(candidate, model, nodes, vrc, assembly, result);
        }
        else if (wear)
            Worn(candidate, model, assembly, result);
    }

    // partial rotation placement, file and our quaternion can differ by sign so apply to the sign nearest current
    // pose
    // reader can slip pivot helpers above a bone, bloody thing, so take a bones pose against its nearest real parent -xlinka
    private static void ApplyPoseOverrides(UnityImportCandidate candidate, NodeIndex nodes, float unit)
        => ApplyPoseOverrides(candidate.TransformOverrides, nodes.ById, unit);

    // turnedRoot carries the files axis turn the project keeps on the top nodes, so those poses read against the model root - xlinka
    private static void ApplyPoseOverrides(Dictionary<long, Dictionary<string, float>> overrides, Func<long, Slot?> byId, float unit,
        Slot? turnedRoot = null)
    {
        if (overrides.Count == 0)
            return;
        var top = turnedRoot?.Parent != null && !IsIdentity(turnedRoot.LocalRotation.Value) ? turnedRoot : null;
        var root = new HashSet<long>
        {
            UnityModelMeta.ObjectId("Transform", "", true), UnityModelMeta.ObjectId("Transform", "", false),
            UnityModelMeta.GameObjectId("", true), UnityModelMeta.GameObjectId("", false),
        };
        int applied = 0, missed = 0;
        foreach (var (id, fields) in overrides)
        {
            if (root.Contains(id))
                continue;
            if (byId(id) is not { } slot || slot.Parent == null)
            {
                missed++;
                continue;
            }
            applied++;

            var frame = slot.Parent;
            while (frame.Parent != null && (frame.SlotName.Value ?? "").Contains("$AssimpFbx$", StringComparison.Ordinal))
                frame = frame.Parent;
            if (top != null && ReferenceEquals(frame, top))
                frame = top.Parent!;
            bool direct = ReferenceEquals(frame, slot.Parent);
            var localPosition = direct ? slot.LocalPosition.Value : frame.GlobalPointToLocal(slot.GlobalPosition);
            var localRotation = direct ? slot.LocalRotation.Value : frame.GlobalRotationToLocal(slot.GlobalRotation);

            var p = localPosition * unit;
            var position = new float3(-p.x, p.y, p.z);
            var have = new floatQ(localRotation.x, -localRotation.y, -localRotation.z, localRotation.w);
            var scale = slot.LocalScale.Value;
            bool moved = false, sized = false;
            float? qx = null, qy = null, qz = null, qw = null;
            foreach (var (field, value) in fields)
            {
                switch (field)
                {
                    case "m_LocalPosition.x": position.x = value; moved = true; break;
                    case "m_LocalPosition.y": position.y = value; moved = true; break;
                    case "m_LocalPosition.z": position.z = value; moved = true; break;
                    case "m_LocalRotation.x": qx = value; break;
                    case "m_LocalRotation.y": qy = value; break;
                    case "m_LocalRotation.z": qz = value; break;
                    case "m_LocalRotation.w": qw = value; break;
                    case "m_LocalScale.x": scale.x = value; sized = true; break;
                    case "m_LocalScale.y": scale.y = value; sized = true; break;
                    case "m_LocalScale.z": scale.z = value; sized = true; break;
                }
            }

            bool turned = qx.HasValue || qy.HasValue || qz.HasValue || qw.HasValue;
            var rotation = have;
            if (turned)
            {
                var asIs = Fill(have, qx, qy, qz, qw);
                var flipped = Fill(new floatQ(-have.x, -have.y, -have.z, -have.w), qx, qy, qz, qw);
                rotation = MathF.Abs(floatQ.Dot(asIs, have)) >= MathF.Abs(floatQ.Dot(flipped, have)) ? asIs : flipped;
            }

            // back to ours, X flipped, divided by unit
            if (moved)
            {
                var ours = new float3(-position.x, position.y, position.z) / unit;
                if (direct)
                    slot.LocalPosition.Value = ours;
                else
                    slot.GlobalPosition = frame.LocalPointToGlobal(ours);
            }
            if (turned)
            {
                var ours = new floatQ(rotation.x, -rotation.y, -rotation.z, rotation.w);
                if (direct)
                    slot.LocalRotation.Value = ours;
                else
                    slot.GlobalRotation = frame.GlobalRotation * ours;
            }
            if (sized)
                slot.LocalScale.Value = scale;
        }
        Logger.Debug($"UnityPackage: pose overrides on {applied} nodes, {missed} not found");
    }

    private static floatQ Fill(floatQ q, float? x, float? y, float? z, float? w)
        => new floatQ(x ?? q.x, y ?? q.y, z ?? q.z, w ?? q.w).Normalized;

    private static void MoveRehungNodes(UnityImportCandidate candidate, NodeIndex nodes)
    {
        // only the model's own nodes, looked up without creating anything. a renamed object doesn't count
        Slot? Own(UnityNodeRef node)
        {
            if (node.Part != null || node.Path == null)
                return null;
            if (nodes.ByPath(node.Path) is { } byPath)
                return byPath;
            int slash = node.Path.LastIndexOf('/');
            return nodes.ByName(slash >= 0 ? node.Path[(slash + 1)..] : node.Path) is { } byName && !nodes.IsAdded(byName) ? byName : null;
        }
        // a node still at the files own path wasnt moved, even if something else shares its name like an empty named
        // after a bone to hold its jiggle settings. a name used twice doesnt count as moved either
        var stays = new HashSet<Slot>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in candidate.NodesByPath.Values)
        {
            if (node.Path == null)
                continue;
            if (nodes.ByPath(node.Path) is { } kept)
                stays.Add(kept);
            var leaf = node.Path[(node.Path.LastIndexOf('/') + 1)..];
            names[leaf] = names.GetValueOrDefault(leaf) + 1;
        }
        int moved = 0;
        foreach (var node in candidate.NodesByPath.Values)
        {
            if (node.Path == null || node.Parent == null || nodes.ByPath(node.Path) != null)
                continue;
            if (names.GetValueOrDefault(node.Path[(node.Path.LastIndexOf('/') + 1)..]) != 1)
                continue;
            if (Own(node) is not { } slot || stays.Contains(slot) || Own(node.Parent) is not { } parent)
                continue;
            parent = nodes.Inside(parent);
            var own = slot.Parent;
            while (own?.Parent != null && (own.SlotName.Value ?? "").Contains("$AssimpFbx$", StringComparison.Ordinal))
                own = own.Parent;
            if (own == null || ReferenceEquals(own, parent) || ReferenceEquals(parent, slot) || parent.IsDescendantOf(slot))
                continue;
            slot.SetParent(parent, preserveGlobalTransform: true);
            moved++;
        }
        if (moved > 0)
            Logger.Debug($"UnityPackage: {moved} model nodes moved under the objects the project hung them from");
    }

    private static void ApplyAvatar(UnityImportCandidate candidate, Slot model, NodeIndex nodes, UnityModelMeta meta, UnityImportResult result, float unit)
    {

        if (candidate.ViewPosition is { } view)
        {
            var place = model.FindChild("AvatarReferences", recursive: false)?.FindChild("View", recursive: false);
            if (place?.Parent is { } refs)
            {
                // descriptor view offset is right/up/front of the avatar, in units scaled by the descriptor object,
                // which the import drops
                // the references frame is already turned to face the body, so read the body's front off the rig,
                // don't assume an axis -xlinka
                float3 up = refs.GlobalDirectionToLocal(float3.Up);
                up = up.LengthSquared > 1e-8f ? up.Normalized : float3.Up;
                float3 front = new float3(0f, 0f, -1f);
                var rig = model.GetComponent<HumanoidRig>() ?? model.GetComponentInChildren<HumanoidRig>();
                if (rig?.GuessForwardAxis() is { } forward)
                {
                    float3 f = refs.GlobalDirectionToLocal(forward);
                    f -= up * float3.Dot(f, up);
                    if (f.LengthSquared > 1e-8f)
                        front = f.Normalized;
                }
                float3 right = float3.Cross(front, up).Normalized;
                place.LocalPosition.Value = (right * view.x + up * view.y + front * view.z) / (unit * candidate.ViewRootScale);
                result.Notes.Add("Viewpoint taken from the avatar descriptor.");
            }
        }

        if (candidate.VisemeShapes.Count > 0 && candidate.VisemeMesh != null)
        {
            var meshSlot = nodes.Resolve(candidate.VisemeMesh);
            var mesh = meshSlot?.GetComponent<SkinnedMeshRenderer>() ?? meshSlot?.GetComponentInChildren<SkinnedMeshRenderer>();
            if (mesh != null)
            {
                var driver = model.GetComponent<VisemeWeightDriver>() ?? model.AttachComponent<VisemeWeightDriver>();
                driver.ShapeMesh.Target = mesh;
                driver.ShapeNames.Clear();
                foreach (var shape in candidate.VisemeShapes)
                    driver.ShapeNames.Add(shape);
                result.VisemesMapped = true;
            }
        }

        var colliders = new Dictionary<long, ISpringCollider?>();
        var heldRoots = HeldRoots(candidate, nodes);
        foreach (var part in candidate.Chains)
        {
            try
            {
                if (BuildChain(candidate, part, nodes, colliders, unit, result, heldRoots))
                    result.Chains++;
                else
                    result.ChainsSkipped++;
            }
            catch (Exception ex)
            {
                result.ChainsSkipped++;
                Logger.Warn($"UnityPackage: a bone chain on '{part.Node.Name}' could not be built: {ex.Message}");
            }
        }
        foreach (var collider in colliders.Values)
            if (collider != null)
                result.Colliders++;

        foreach (var link in candidate.Links)
        {
            try
            {
                var problem = candidate.WearOn != null ? WearLink(candidate, link, nodes, meta, result) : ApplyLink(candidate, link, nodes, meta, model, result);
                if (problem == null)
                    result.Links++;
                else
                {
                    result.LinksSkipped++;
                    result.LinkWarnings.Add(problem);
                }
            }
            catch (Exception ex)
            {
                result.LinksSkipped++;
                result.LinkWarnings.Add(UnityImportLocale.LinkNotApplied(link.Node.Name).Resolve());
                Logger.Warn($"UnityPackage: an armature link on '{link.Node.Name}' could not be applied: {ex.Message}");
            }
        }
    }

    // null once the link is on, else the line the summary shows, naming what it could not find or move
    private static string? ApplyLink(UnityImportCandidate candidate, UnityComponentRef link, NodeIndex nodes, UnityModelMeta meta, Slot model, UnityImportResult result)
    {
        var data = link.Data;
        string owner = link.Node.Name;
        if (data == null)
            return UnityImportLocale.LinkNotApplied(owner).Resolve();
        long propId = data["propBone"]?.Ref.FileId ?? 0;
        var propRef = propId != 0 ? candidate.ResolveObject(propId) : link.Node;
        var prop = propRef != null ? nodes.Resolve(propRef) : null;
        if (prop == null)
            return UnityImportLocale.LinkNoProp(owner, propRef?.Name is { Length: > 0 } name ? name : owner).Resolve();

        var target = LinkTarget(candidate, data, nodes, meta);
        if (target == null)
            return UnityImportLocale.LinkNoTarget(owner, LinkTargetName(candidate, data, meta)).Resolve();
        if (ReferenceEquals(target, prop) || target.IsDescendantOf(prop))
            return UnityImportLocale.LinkOntoItself(owner, target.SlotName.Value ?? "").Resolve();
        var left = ApplyArmatureLink(data, prop, target, nodes, LinkWorldUnitScale(model, candidate.RootScale), result);
        return left.Count == 0 ? null
            : UnityImportLocale.LinkBonesLeft(owner, target.SlotName.Value ?? "", string.Join(", ", left.Take(6)) + (left.Count > 6 ? ", ..." : "")).Resolve();
    }

    // what the link asked for, the humanoid bone with the models own name for it, or the path it gave
    private static string LinkTargetName(UnityImportCandidate candidate, UnityNode data, UnityModelMeta meta)
    {
        string Human(int index)
        {
            var label = UnityModelMeta.HumanBoneLabel(index) ?? index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return meta.HumanBone(index) is { } bone && bone != label ? $"{label} ({bone})" : label;
        }
        if (LinkVersion(data) < 6)
        {
            var path = data["bonePathOnAvatar"]?.Text;
            return !string.IsNullOrWhiteSpace(path) ? path : Human(data["boneOnAvatar"]?.Int() ?? 0);
        }
        if (data["linkTo"] is not UnitySeq targets || targets.Items.Count == 0)
            return Human(0);
        var first = targets.Items[0];
        var offset = first["offset"]?.Text ?? "";
        if ((first["useObj"]?.Int() ?? 0) != 0)
        {
            long obj = first["obj"]?.Ref.FileId ?? 0;
            var name = obj != 0 ? candidate.ResolveObject(obj)?.Name : null;
            return (name ?? "?") + (offset.Length > 0 ? "/" + offset : "");
        }
        if ((first["useBone"]?.Int(1) ?? 1) != 0)
            return Human(first["bone"]?.Int() ?? 0) + (offset.Length > 0 ? "/" + offset : "");
        return offset;
    }

    private static Slot? LinkTarget(UnityImportCandidate candidate, UnityNode data, NodeIndex nodes, UnityModelMeta meta)
    {
        Slot? Human(int index) => meta.HumanBone(index) is { } name ? nodes.ByName(name) : null;
        if (LinkVersion(data) < 6)
        {
            var path = data["bonePathOnAvatar"]?.Text;
            if (!string.IsNullOrWhiteSpace(path))
                return nodes.AtPath(path);
            var primary = Human(data["boneOnAvatar"]?.Int() ?? 0);
            if (primary != null)
                return primary;
            if (data["fallbackBones"] is UnitySeq fallback)
                foreach (var bone in fallback.Items)
                    if (Human(bone.Int()) is { } found)
                        return found;
            return null;
        }
        if (data["linkTo"] is not UnitySeq targets)
            return Human(0);
        foreach (var item in targets.Items)
        {
            Slot? at = null;
            var offset = item["offset"]?.Text ?? "";
            if ((item["useObj"]?.Int() ?? 0) != 0)
            {
                long obj = item["obj"]?.Ref.FileId ?? 0;
                at = obj != 0 && candidate.ResolveObject(obj) is { } r ? nodes.Resolve(r) : null;
            }
            else if ((item["useBone"]?.Int(1) ?? 1) != 0)
                at = Human(item["bone"]?.Int() ?? 0);
            else
            {
                at = offset.Length > 0 ? nodes.AtPath(offset) : nodes.ImportRoot ?? nodes.PathTop ?? nodes.Top;
                offset = "";
            }
            if (at != null && offset.Length > 0)
                at = Descend(nodes.Inside(at), offset);
            if (at != null)
                return at;
        }
        return null;
    }

    private static Slot? Descend(Slot from, string path)
    {
        var current = from;
        foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Children.FirstOrDefault(c => c.SlotName.Value == name);
            if (current == null)
                return null;
        }
        return current;
    }

    private static bool BuildChain(UnityImportCandidate candidate, UnityComponentRef part, NodeIndex nodes,
        Dictionary<long, ISpringCollider?> colliders, float unit, UnityImportResult result, HashSet<Slot> heldRoots)
    {
        var doc = part.Doc;
        bool physBone = part.Type == UnityComponentRef.Kind.PhysBone;
        var root = ChainRoot(candidate, part, nodes);
        if (root == null)
            return false;

        // chain goes on the object the script was on, so deactivating that object stops it like it stopped the
        // script. a chain on its root bone would keep running with its object off
        var owner = nodes.Resolve(part.Node) ?? root;
        var chain = owner.AttachComponent<SpringChain>();
        chain.Root.Target = root;
        chain.SetupFromChildren();
        // objects and placed models parented inside the chain follow it, they don't join it
        // with no model file every object is the project's, and the bones are the ones the skin reads
        var skin = candidate.OwnObjects ? nodes.ImportRoot?.GetComponent<SkeletonBuilder>() : null;
        for (int i = chain.Bones.Count - 1; i >= 0; i--)
            if (i < chain.Bones.Count && chain.Bones[i] is { } bone && !ReferenceEquals(bone, root) && nodes.IsAdded(bone)
                && !(skin != null && skin.BoneSlots.Contains(bone)))
                RemoveSubtree(chain, bone);
        chain.Enabled.Value = part.Enabled;
        Script(result, owner, chain);

        var ignored = physBone ? doc["ignoreTransforms"] : doc["m_Exclusions"];
        if (ignored is UnitySeq list)
        {
            foreach (var item in list.Items)
            {
                var skip = candidate.ResolveTransform(item.Ref.FileId) is { } r ? nodes.Resolve(r) : null;
                if (skip != null)
                    RemoveSubtree(chain, skip);
            }
        }
        // the model readers pivot helpers, $AssimpFbx$, between bones arent bones, fucking things. the bone below
        // hangs
        // from the bone above and the helper keeps its pose
        for (int i = chain.Bones.Count - 1; i > 0; i--)
            if (chain.Bones[i] is { } helper && (helper.SlotName.Value ?? "").Contains("$AssimpFbx$", StringComparison.Ordinal))
                chain.Bones.RemoveAt(i);

        var gs = root.GlobalScale;
        float unityScale = (MathF.Abs(gs.x) + MathF.Abs(gs.y) + MathF.Abs(gs.z)) / 3f / unit;

        if (physBone)
        {
            ApplyPhysBone(chain, doc, unit, heldRoots.Contains(root));
        }
        else
        {
            chain.SwingRoot.Value = !heldRoots.Contains(root);
            float damping = System.Math.Clamp(doc["m_Damping"]?.Float(0.1f) ?? 0.1f, 0f, 0.99f);
            chain.Damping.Value = -MathF.Log(1f - damping) * 60f;
            chain.Elasticity.Value = MathF.Max(1f, (doc["m_Elasticity"]?.Float(0.1f) ?? 0.1f) * 3600f);
            chain.Stiffness.Value = System.Math.Clamp(doc["m_Stiffness"]?.Float(0.1f) ?? 0.1f, 0f, 1f);
            chain.Inertia.Value = System.Math.Clamp(doc["m_Inert"]?.Float() ?? 0f, 0f, 1f);
            chain.BoneRadius.Value = (doc["m_Radius"]?.Float() ?? 0f) / unit;
            var force = Vector(doc["m_Gravity"]) + Vector(doc["m_Force"]);
            chain.Gravity.Value = Mirror(force) * (3600f * unityScale);
            chain.SimulateTips.Value = (doc["m_EndLength"]?.Float() ?? 0f) > 0f || Vector(doc["m_EndOffset"]).LengthSquared > 1e-10f;
            chain.AllowGrab.Value = false;
        }

        var colliderList = (physBone ? doc["colliders"] : doc["m_Colliders"]) as UnitySeq;
        if (colliderList != null)
        {
            foreach (var item in colliderList.Items)
            {
                long id = item.Ref.FileId;
                if (id == 0)
                    continue;
                if (!colliders.TryGetValue(id, out var collider))
                {
                    collider = candidate.Colliders.TryGetValue(id, out var source) ? BuildCollider(candidate, source, nodes, unit) : null;
                    colliders[id] = collider;
                    CollideSegments(collider, source);
                    if (collider is Component built && source != null)
                    {
                        built.Enabled.Value = source.Enabled;
                        Script(result, nodes.Resolve(source.Node), built);
                    }
                }
                if (collider != null)
                    chain.Colliders.Add(collider);
            }
        }
        return true;
    }

    private static ISpringCollider? BuildCollider(UnityImportCandidate candidate, UnityComponentRef part, NodeIndex nodes, float unit)
    {
        var doc = part.Doc;
        Slot? host;
        float radius, height;
        float3 center;
        floatQ rotation = floatQ.Identity;
        bool inside = false;
        if (part.Type == UnityComponentRef.Kind.PhysBoneCollider)
        {
            int shape = doc["shapeType"]?.Int() ?? 0;
            if ((doc["insideBounds"]?.Int() ?? 0) != 0)
                return BuildInside(candidate, part, nodes, unit);
            long rootId = doc["rootTransform"]?.Ref.FileId ?? 0;
            var at = rootId != 0 ? candidate.ResolveTransform(rootId) : part.Node;
            host = at != null ? nodes.Resolve(at) : null;
            if (shape == 2)
                return host != null ? BuildPlane(host, doc, unit) : null;
            radius = doc["radius"]?.Float() ?? 0f;
            height = shape == 1 ? doc["height"]?.Float() ?? 0f : 0f;
            center = Vector(doc["position"]);
            if (doc["rotation"] is { } r)
                rotation = MirrorRotation(new floatQ(r["x"]?.Float() ?? 0f, r["y"]?.Float() ?? 0f, r["z"]?.Float() ?? 0f, r["w"]?.Float(1f) ?? 1f));
        }
        else
        {
            // a bound of 1 keeps the bones inside the shape
            inside = (doc["m_Bound"]?.Int() ?? 0) != 0;
            host = nodes.Resolve(part.Node);
            radius = doc["m_Radius"]?.Float() ?? 0f;
            height = doc["m_Height"]?.Float() ?? 0f;
            center = Vector(doc["m_Center"]);
            // package capsule runs along the m_Direction axis, ours along Y
            rotation = (doc["m_Direction"]?.Int(1) ?? 1) switch
            {
                0 => floatQ.AxisAngle(new float3(0f, 0f, 1f), MathF.PI * 0.5f),
                2 => floatQ.AxisAngle(new float3(1f, 0f, 0f), MathF.PI * 0.5f),
                _ => floatQ.Identity,
            };
        }
        if (host == null || radius <= 0f)
            return null;

        var offset = Mirror(center) / unit;
        bool capsule = height > radius * 2f;
        Slot target = host;
        if (capsule && !IsIdentity(rotation))
        {
            target = host.AddSlot("Collider");
            target.LocalPosition.Value = offset;
            target.LocalRotation.Value = rotation;
            offset = float3.Zero;
        }
        if (capsule)
        {
            var c = target.AttachComponent<SpringCapsuleCollider>();
            c.Radius.Value = radius / unit;
            c.Height.Value = height / unit;
            c.Offset.Value = offset;
            c.Inside.Value = inside;
            return c;
        }
        var sphere = target.AttachComponent<SpringSphereCollider>();
        sphere.Radius.Value = radius / unit;
        sphere.Offset.Value = offset;
        sphere.Inside.Value = inside;
        return sphere;
    }

    // plane normal is the collider's rotated local up
    private static ISpringCollider BuildPlane(Slot host, UnityDocument doc, float unit)
    {
        var rotation = floatQ.Identity;
        if (doc["rotation"] is { } r)
            rotation = MirrorRotation(new floatQ(r["x"]?.Float() ?? 0f, r["y"]?.Float() ?? 0f, r["z"]?.Float() ?? 0f, r["w"]?.Float(1f) ?? 1f));
        var plane = host.AttachComponent<SpringPlaneCollider>();
        plane.Offset.Value = Mirror(Vector(doc["position"])) / unit;
        plane.Normal.Value = rotation * float3.Up;
        return plane;
    }

    private static void Script(UnityImportResult result, Slot? owner, Component component)
    {
        if (owner == null)
            return;
        if (!result.Scripts.TryGetValue(owner, out var list))
            result.Scripts[owner] = list = new List<Component>();
        list.Add(component);
    }

    private static void RemoveSubtree(SpringChain chain, Slot top)
    {
        for (int i = chain.Bones.Count - 1; i >= 0; i--)
        {
            var bone = chain.Bones[i];
            if (bone != null && (ReferenceEquals(bone, top) || bone.IsDescendantOf(top)))
                chain.Bones.RemoveAt(i);
        }
    }

    private static float3 Vector(UnityNode? node)
        => node == null ? float3.Zero : new float3(node["x"]?.Float() ?? 0f, node["y"]?.Float() ?? 0f, node["z"]?.Float() ?? 0f);

    private static float3 Mirror(float3 v) => new(-v.x, v.y, v.z);

    private static floatQ MirrorRotation(floatQ q) => new(q.x, -q.y, -q.z, q.w);

    private static bool IsIdentity(floatQ q) => MathF.Abs(q.x) < 1e-5f && MathF.Abs(q.y) < 1e-5f && MathF.Abs(q.z) < 1e-5f;

    internal sealed class NodeIndex
    {
        private readonly float _toLocal;
        private readonly Dictionary<long, Slot> _byId = new();
        private readonly Dictionary<string, Slot> _byPath = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Slot?> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<UnityNodeRef, Slot> _made = new();
        private readonly IReadOnlyDictionary<string, UnityNodeRef> _sourceNodes;
        private readonly Dictionary<UnityModelPart, Dictionary<long, Slot>> _partIds = new();
        private readonly Dictionary<Slot, Slot> _tops = new();
        // things hung from a model's root pose in model slot space, not the reader's root node, which has the axis turn
        // the main model's slot also turns to face the body's front, which its root node takes back
        // so its frame keeps the slot's place and size but the parent's turn
        private readonly Dictionary<Slot, (Slot Model, bool Turned)> _frames = new();
        // our local units per project unit, under a model slot or a created object
        private readonly Dictionary<Slot, float> _units = new();
        // outfit slots an armature link moved, with the body slot each went onto, plus the outfit slots they were
        // moved out of
        internal readonly List<(Slot Bone, Slot Target)> Linked = new();
        internal readonly List<Slot> LeftBehind = new();

        public NodeIndex(Slot? nodeRoot, UnityModelMeta meta, float toLocal, IReadOnlyDictionary<string, UnityNodeRef> sourceNodes)
        {
            _toLocal = toLocal;
            _sourceNodes = sourceNodes;
            Top = Index(nodeRoot, meta, _byId, _byPath, _byName);
            if (nodeRoot != null && Top != null)
                _tops[nodeRoot] = Top;
            foreach (var (path, slot) in _byPath)
            {
                if (!_modelPaths.TryGetValue(slot, out var paths))
                    _modelPaths[slot] = paths = new List<string>();
                paths.Add(path);
            }
        }

        // the model file's own paths for each of its nodes
        private readonly Dictionary<Slot, List<string>> _modelPaths = new();
        private readonly HashSet<Slot> _rehung = new();

        private static Slot? Index(Slot? nodeRoot, UnityModelMeta meta, Dictionary<long, Slot> byId, Dictionary<string, Slot>? byPath,
            Dictionary<string, Slot?> byName)
        {
            var stack = new Stack<Slot>();
            if (nodeRoot != null)
                foreach (var child in nodeRoot.Children)
                    stack.Push(child);
            while (stack.Count > 0)
            {
                var slot = stack.Pop();
                foreach (var child in slot.Children)
                    stack.Push(child);
                foreach (var path in UnityPackageImporter.UnityPaths(nodeRoot, slot))
                {
                    foreach (bool withRoot in new[] { true, false })
                    {
                        byId.TryAdd(UnityModelMeta.GameObjectId(path, withRoot), slot);
                        foreach (var type in new[] { "Transform", "SkinnedMeshRenderer", "MeshRenderer" })
                            byId.TryAdd(UnityModelMeta.ObjectId(type, path, withRoot), slot);
                    }
                    byPath?.TryAdd(path, slot);
                }
                var name = slot.SlotName.Value ?? "";
                byName[name] = byName.ContainsKey(name) ? null : slot;
            }
            foreach (var (id, named) in meta.NamedIds)
                if (byName.TryGetValue(named.Name, out var slot) && slot != null)
                    byId.TryAdd(id, slot);
            // a file mesh is named for its node, so a renamed object finds the node by the mesh it draws - xlinka
            foreach (var (name, slot) in byName)
                if (slot != null && name.Length > 0)
                    byId.TryAdd(UnityModelMeta.NamedObjectId("Mesh", name), slot);

            if (nodeRoot == null)
                return null;
            var top = nodeRoot.ChildCount == 1 ? nodeRoot.Children.First() : nodeRoot;
            foreach (bool withRoot in new[] { true, false })
            {
                byId.TryAdd(UnityModelMeta.GameObjectId("", withRoot), top);
                byId.TryAdd(UnityModelMeta.ObjectId("Transform", "", withRoot), top);
            }
            byId.TryAdd(400000, top);
            byId.TryAdd(100000, top);
            byPath?.TryAdd("", top);
            return top;
        }

        // another model file placed inside the avatar, imported under its own model slot. that slot is its root and
        // carries the placement's pose and active state, so a toggle or link on the root takes the whole model
        // objects the project added under the root stay beside its nodes
        public void AddPart(UnityModelPart part, Slot model, Slot? nodeRoot, float unit)
        {
            var ids = new Dictionary<long, Slot>();
            var top = Index(nodeRoot, part.Meta, ids, null, new Dictionary<string, Slot?>(StringComparer.Ordinal)) ?? model;
            foreach (bool withRoot in new[] { true, false })
            {
                ids[UnityModelMeta.GameObjectId("", withRoot)] = model;
                ids[UnityModelMeta.ObjectId("Transform", "", withRoot)] = model;
            }
            ids[400000] = model;
            ids[100000] = model;
            _partIds[part] = ids;
            _tops[model] = top;
            if (nodeRoot != null)
                _tops[nodeRoot] = top;
            _frames[top] = (model, false);
            _units[model] = unit;
            _added.Add(model);
        }

        // main model slot, and the avatar root when it's a project object not a model, both use the main model's unit
        public void SetMain(Slot model, float unit, bool authoredRoot)
        {
            _units[model] = unit;
            if (Top != null)
            {
                _tops[model] = Top;
                _frames[Top] = (model, true);
            }
            if (authoredRoot)
            {
                ImportRoot = model;
                PathTop = model;
            }
        }

        public Slot? ImportRoot { get; private set; }

        // animation paths start here, the avatar root
        public Slot? PathTop { get; private set; }

        public Slot? ByName(string name) => _byName.TryGetValue(name, out var slot) ? slot : null;

        public Slot? ByPath(string path) => _byPath.TryGetValue(path, out var slot) ? slot : null;

        public bool InSource(string path) => _sourceNodes.ContainsKey(path) || _byPath.ContainsKey(path);

        public Slot? ById(long id) => _byId.TryGetValue(id, out var slot) ? slot : null;

        public Slot? PartById(UnityModelPart part, long id)
            => _partIds.TryGetValue(part, out var ids) && ids.TryGetValue(id, out var slot) ? slot : null;

        public Slot? AtPath(string path)
        {
            if (PathTop == null && _byPath.TryGetValue(path, out var known))
                return known;
            var current = PathTop ?? Top;
            if (current == null)
                return null;
            foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                Slot? next = null;
                foreach (var child in current.Children)
                {
                    if (child.SlotName.Value == name)
                    {
                        next = child;
                        break;
                    }
                }
                if (next == null)
                {
                    if (_snapshot.TryGetValue(path, out var moved) && !moved.IsDestroyed)
                        return moved;
                    return _sourceNodes.TryGetValue(path, out var source) ? Resolve(source) : null;
                }
                current = _tops.TryGetValue(next, out var top) ? top : next;
            }
            return current;
        }

        // taken before links move outfit bones, paths rewritten by the projects tools still name the old place
        private readonly Dictionary<string, Slot> _snapshot = new(StringComparer.Ordinal);

        public void SnapshotPaths()
        {
            var start = PathTop ?? Top;
            if (start == null)
                return;
            var stack = new Stack<(Slot Slot, string Path)>();
            stack.Push((start, ""));
            while (stack.Count > 0)
            {
                var (slot, path) = stack.Pop();
                foreach (var child in slot.Children)
                {
                    var childPath = path.Length == 0 ? child.SlotName.Value ?? "" : path + "/" + child.SlotName.Value;
                    _snapshot.TryAdd(childPath, child);
                    stack.Push((_tops.TryGetValue(child, out var top) ? top : child, childPath));
                }
            }
        }

        public Slot? Top { get; private set; }

        public Slot? Resolve(UnityNodeRef node)
        {
            if (node.IsImportRoot)
                return ImportRoot ?? Top;
            if (node.ModelId != 0)
            {
                var ids = node.Part == null ? _byId : _partIds.GetValueOrDefault(node.Part);
                if (ids == null)
                    return null;
                if (ids.TryGetValue(node.ModelId, out var slot) || (node.ModelIdAlt != 0 && ids.TryGetValue(node.ModelIdAlt, out slot)))
                    return slot;
                return null;
            }
            if (node.Path != null)
            {
                if (_byPath.TryGetValue(node.Path, out var byPath))
                    return byPath;
                int slash = node.Path.LastIndexOf('/');
                var leaf = slash >= 0 ? node.Path[(slash + 1)..] : node.Path;
                if (_byName.TryGetValue(leaf, out var byName) && byName != null && UnderOwnParent(node, byName))
                    return byName;
                if (byName != null && Rehang(node, byName) is { } rehung)
                    return rehung;
            }
            if (node.Parent == null)
                return null;
            if (_made.TryGetValue(node, out var made))
                return made;
            var parent = Resolve(node.Parent);
            if (parent == null)
                return null;
            parent = Inside(parent);
            float unit = UnitOf(parent);
            var slotMade = parent.AddSlot(string.IsNullOrEmpty(node.Name) ? "Added" : node.Name);
            Pose(slotMade, parent, node.Position, node.Rotation, node.Scale);
            slotMade.ActiveSelf.Value = node.Active;
            _made[node] = slotMade;
            _added.Add(slotMade);
            _units[slotMade] = unit;
            if (node.Path != null)
                _byPath[node.Path] = slotMade;
            return slotMade;
        }

        // a model node found by its name alone only counts when it hangs under what the objects own parent became.
        // an added rig helper called Head or Spine would land on the models Head or Spine otherwise, and every
        // constraint, solver and link on the helper goes with it -xlinka
        private bool UnderOwnParent(UnityNodeRef node, Slot named)
        {
            if (node.Parent == null || node.Parent.IsImportRoot)
                return true;
            var parent = Resolve(node.Parent);
            return parent == null || ReferenceEquals(named.Parent, parent) || named.IsDescendantOf(parent);
        }

        // an unpacked body's node the project hung under another of its objects. the file's own node moves there,
        // no copy beside it. a copy was what jiggle, constraints and links moved while the skin drew the file's node,
        // so a dog whose whole feral rig hangs under its walking rig stood stiff and never wagged - xlinka
        private Slot? Rehang(UnityNodeRef node, Slot model)
        {
            if (node.Path == null || node.Parent == null || IsAdded(model) || _rehung.Contains(model) || ReferenceEquals(model, Top))
                return null;
            // the project still keeps an object at the node's own place, so this one is another of the same name
            if (_modelPaths.TryGetValue(model, out var own) && own.Any(p => _sourceNodes.ContainsKey(p)))
                return null;
            // another object of the same name keeps more of the file's own path, the node is that one's. whichever
            // came first took it before, so a leg swap rig of the same bone names walked off with the dog's thighs - xlinka
            if (own is { Count: > 0 } && OthersCloser(node.Path, own))
                return null;
            var parent = Resolve(node.Parent);
            if (parent == null)
                return null;
            parent = Inside(parent);
            if (ReferenceEquals(parent, model) || parent.IsDescendantOf(model))
                return null;
            model.SetParent(parent, preserveGlobalTransform: false);
            Pose(model, parent, node.Position, node.Rotation, node.Scale);
            model.ActiveSelf.Value = node.Active;
            _rehung.Add(model);
            _byPath[node.Path] = model;
            return model;
        }

        private Dictionary<string, List<string>>? _sourceByLeaf;

        private bool OthersCloser(string path, List<string> own)
        {
            _sourceByLeaf ??= _sourceNodes.Keys.GroupBy(Leaf, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            if (!_sourceByLeaf.TryGetValue(Leaf(path), out var named) || named.Count < 2)
                return false;
            int mine = own.Max(p => SharedTail(p, path));
            return named.Any(other => !string.Equals(other, path, StringComparison.Ordinal) && own.Max(p => SharedTail(p, other)) > mine);
        }

        private static string Leaf(string path) => path[(path.LastIndexOf('/') + 1)..];

        // how many names two paths share counted from the end - xlinka
        private static int SharedTail(string a, string b)
        {
            var x = a.Split('/');
            var y = b.Split('/');
            int n = 0;
            while (n < x.Length && n < y.Length && string.Equals(x[^(n + 1)], y[^(n + 1)], StringComparison.Ordinal))
                n++;
            return n;
        }

        // true for slots created for project-added objects or another placed model's slot
        public bool IsAdded(Slot slot) => _added.Contains(slot);

        private readonly HashSet<Slot> _added = new();

        // where children of this slot go, inside a model slot next to the models own nodes
        public Slot Inside(Slot slot) => _tops.TryGetValue(slot, out var top) ? top : slot;

        public void RememberUnit(Slot slot, float unit) => _units[slot] = unit;

        public void Pose(Slot slot, Slot parent, float3 position, floatQ rotation, float3 scale)
        {
            float unit = UnitOf(parent);
            if (ReferenceEquals(slot.Parent, parent) && (!_frames.TryGetValue(parent, out var own) || ReferenceEquals(own.Model, parent)))
            {
                slot.LocalPosition.Value = Mirror(position) / unit;
                slot.LocalRotation.Value = MirrorRotation(rotation);
                slot.LocalScale.Value = scale;
                return;
            }
            var frame = parent;
            var turn = parent.GlobalRotation;
            if (_frames.TryGetValue(parent, out var entry) && !ReferenceEquals(entry.Model, parent))
            {
                frame = entry.Model;
                turn = entry.Turned ? frame.Parent?.GlobalRotation ?? floatQ.Identity : frame.GlobalRotation;
            }
            var want = frame.GlobalScale;
            slot.GlobalPosition = frame.GlobalPosition + turn * (Mirror(position) / unit * want);
            slot.GlobalRotation = turn * MirrorRotation(rotation);
            var have = slot.Parent?.GlobalScale ?? float3.One;
            slot.LocalScale.Value = new float3(scale.x * want.x / have.x, scale.y * want.y / have.y, scale.z * want.z / have.z);
        }

        // one project length unit in this slot's local space
        public float UnitOf(Slot slot)
        {
            for (var s = slot; s != null; s = s.Parent)
                if (_units.TryGetValue(s, out var unit))
                    return unit;
            return 1f / _toLocal;
        }
    }
}
