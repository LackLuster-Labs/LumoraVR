// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private readonly record struct ImportedLinkPair(Slot Source, Slot Frame, Slot Target, float SourceUnit, float TargetUnit);

    // the names of the bones it could not move onto the avatar, empty once the whole link is on
    private static List<string> ApplyArmatureLink(UnityNode data, Slot prop, Slot target, NodeIndex nodes, float3 worldUnitScale, UnityImportResult result)
    {
        bool externalSkin = LinkVersion(data) < 7 && ExternalSkinReference(prop, nodes);
        var settings = ReadLinkSettings(data, externalSkin);
        var pairs = CollectLinkPairs(data, prop, target, nodes, settings.Recursive);
        var root = pairs[0];
        var left = new List<string>();
        if (ReferenceEquals(root.Source, root.Target) || root.Target.IsDescendantOf(root.Source))
        {
            left.Add(prop.SlotName.Value ?? "");
            return left;
        }
        float factor = LinkScaleFactor(settings, root.Frame.GlobalScale.x / root.SourceUnit, root.Target.GlobalScale.x / root.TargetUnit);
        for (int i = pairs.Count - 1; i >= 0; i--)
        {
            var pair = pairs[i];
            var source = pair.Source;
            var frame = pair.Frame;
            var parent = pair.Target;
            if (source.IsDestroyed || frame.IsDestroyed || parent.IsDestroyed || ReferenceEquals(source, parent) || parent.IsDescendantOf(source))
            {
                left.Add(source.SlotName.Value ?? "");
                continue;
            }
            var position = settings.Position ? parent.GlobalPosition : frame.GlobalPosition;
            var rotation = settings.Rotation ? parent.GlobalRotation : frame.GlobalRotation;
            var scale = settings.ForceOne ? worldUnitScale * pair.SourceUnit
                : settings.Scale ? LinkScale(parent.GlobalScale, pair.SourceUnit, pair.TargetUnit, factor) : frame.GlobalScale;
            if (!float4x4.TRS(position, rotation, scale).IsFinite)
            {
                left.Add(source.SlotName.Value ?? "");
                continue;
            }
            var before = source.Parent;
            source.SetParent(parent, preserveGlobalTransform: true);
            if (!ReferenceEquals(source.Parent, parent))
            {
                left.Add(source.SlotName.Value ?? "");
                continue;
            }
            nodes.RememberUnit(source, pair.SourceUnit);
            PlaceLink(source, frame, position, rotation, scale);
            result.LinkBonesMatched++;
            if (before != null && !ReferenceEquals(before, parent))
            {
                nodes.Linked.Add((source, parent));
                nodes.LeftBehind.Add(before);
            }
        }
        return left;
    }

    private static List<ImportedLinkPair> CollectLinkPairs(UnityNode data, Slot prop, Slot target, NodeIndex nodes, bool recursive)
    {
        var tag = data["removeBoneSuffix"]?.Text ?? "";
        if (string.IsNullOrWhiteSpace(tag))
        {
            var own = prop.SlotName.Value ?? "";
            var body = target.SlotName.Value ?? "";
            tag = body.Length > 0 && own != body && own.Contains(body, StringComparison.Ordinal)
                ? own.Replace(body, "", StringComparison.Ordinal) : "";
        }
        var pairs = new List<ImportedLinkPair>();
        var pending = new Stack<(Slot Source, Slot Target)>();
        pending.Push((prop, target));
        while (pending.Count > 0)
        {
            var (source, destination) = pending.Pop();
            var frame = nodes.Inside(source);
            var onto = nodes.Inside(destination);
            pairs.Add(new ImportedLinkPair(source, frame, onto, LinkUnit(nodes.UnitOf(frame)), LinkUnit(nodes.UnitOf(onto))));
            if (!recursive)
                continue;
            foreach (var child in LinkChildren(frame))
            {
                var name = child.SlotName.Value ?? "";
                if (tag.Length > 0)
                    name = name.Replace(tag, "", StringComparison.Ordinal);
                var match = LinkChildren(onto).FirstOrDefault(c => c.SlotName.Value == name
                    && !ReferenceEquals(c, prop) && !c.IsDescendantOf(prop));
                if (match != null)
                    pending.Push((child, match));
            }
        }
        return pairs;
    }

    private static IEnumerable<Slot> LinkChildren(Slot parent)
    {
        foreach (var child in parent.Children)
        {
            if ((child.SlotName.Value ?? "").Contains("$AssimpFbx$", StringComparison.Ordinal))
            {
                foreach (var bone in LinkChildren(child))
                    yield return bone;
            }
            else
                yield return child;
        }
    }

    private static float LinkUnit(float unit) => float.IsFinite(unit) && MathF.Abs(unit) > 1e-8f ? MathF.Abs(unit) : 1f;

    private static float LinkScaleFactor(LinkSettings settings, float sourceScale, float targetScale)
    {
        if (!settings.AutoScale)
            return settings.ScaleFactor;
        if (!settings.Recursive || !float.IsFinite(sourceScale) || !float.IsFinite(targetScale)
            || MathF.Abs(sourceScale) < 1e-8f || MathF.Abs(targetScale) < 1e-8f)
            return 1f;
        float ratio = MathF.Abs(sourceScale / targetScale);
        if (!float.IsFinite(ratio) || ratio <= 0f)
            return 1f;
        if (!settings.PowersOfTen)
            return ratio;
        double exponent = System.Math.Log10(ratio);
        double lower = System.Math.Floor(exponent);
        return (float)System.Math.Pow(10, exponent - lower > 0.75 ? lower + 1 : lower);
    }

    private static float3 LinkScale(float3 targetScale, float sourceUnit, float targetUnit, float factor)
        => targetScale * (sourceUnit / targetUnit * factor);

    private static float3 LinkWorldUnitScale(Slot model, float3 rootScale)
    {
        var pending = new float3(MathF.Abs(rootScale.x), MathF.Abs(rootScale.y), MathF.Abs(rootScale.z));
        if (!(pending.x > 1e-4f && pending.y > 1e-4f && pending.z > 1e-4f && float3.Distance(pending, float3.One) > 1e-4f))
            pending = float3.One;
        var context = model.Parent?.GlobalScale ?? float3.One;
        return new float3(LinkRatio(context.x, pending.x), LinkRatio(context.y, pending.y), LinkRatio(context.z, pending.z));
    }

    private static float LinkRatio(float wanted, float current)
        => float.IsFinite(wanted) && float.IsFinite(current) && MathF.Abs(current) > 1e-8f ? wanted / current : 1f;

    private static void PlaceLink(Slot source, Slot frame, float3 position, floatQ rotation, float3 scale)
    {
        if (ReferenceEquals(source, frame))
        {
            source.GlobalScale = scale;
            source.GlobalRotation = rotation;
            source.GlobalPosition = position;
            return;
        }
        // the model wrapper owns its toggles but the inner root holds the bloody prefab pose - xlinka
        var have = frame.GlobalScale;
        source.GlobalScale *= new float3(LinkRatio(scale.x, have.x), LinkRatio(scale.y, have.y), LinkRatio(scale.z, have.z));
        source.GlobalRotation = (rotation * frame.GlobalRotation.Inverse * source.GlobalRotation).Normalized;
        source.GlobalPosition += position - frame.GlobalPosition;
    }
}
