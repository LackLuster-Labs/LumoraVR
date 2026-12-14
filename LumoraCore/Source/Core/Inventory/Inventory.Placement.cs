// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// save size and rotation relative to the saver when under their root, otherwise relative to the world
// restore that placement relative to the receiving user so different user scales preserve apparent size - xlinka
public static partial class Inventory
{
    private const string PlacementKey = "Placement";

    // world update thread, same as the save that packs the tree
    internal static void NotePlacement(DataTreeDictionary tree, Slot slot)
    {
        if (tree == null || slot == null || slot.IsDestroyed)
            return;
        var user = slot.ActiveUserRoot?.Slot;
        bool relative = user != null && !user.IsDestroyed;
        float3 scale = relative ? user!.GlobalScaleToLocal(slot.GlobalScale) : slot.GlobalScale;
        floatQ rotation = relative ? user!.GlobalRotationToLocal(slot.GlobalRotation) : slot.GlobalRotation;
        if (!Finite(scale) || !(System.MathF.Abs(scale.x * scale.y * scale.z) > 1e-12f))
            return;
        var placement = new DataTreeDictionary();
        placement.Add("UserRelative", relative);
        placement.Add("Scale", Numbers(scale.x, scale.y, scale.z));
        placement.Add("Rotation", Numbers(rotation.x, rotation.y, rotation.z, rotation.w));
        tree.AddOrUpdate(PlacementKey, placement);
    }

    // puts the noted size back, and the turn when asked, against taker, the user it comes out for. a save from before
    // the note keeps its own transform. world update thread -xlinka
    public static void RestorePlacement(Slot slot, DataTreeDictionary? tree, UserRoot? taker, bool turn = true)
    {
        if (slot == null || slot.IsDestroyed || tree?.TryGetDictionary(PlacementKey) is not { } placement)
            return;
        if (Read(placement.TryGetList("Scale"), 3) is not { } s)
            return;
        bool relative = placement.TryGetNode("UserRelative") is DataTreeValue { Value: bool yes } && yes;
        var user = relative ? taker?.Slot : null;
        if (relative && (user == null || user.IsDestroyed))
            user = null;
        var scale = new float3(s[0], s[1], s[2]);
        var global = user != null ? user.LocalScaleToGlobal(in scale) : scale;
        if (Finite(global) && System.MathF.Abs(global.x * global.y * global.z) > 1e-12f)
            slot.GlobalScale = global;
        if (turn && Read(placement.TryGetList("Rotation"), 4) is { } r)
        {
            var rotation = new floatQ(r[0], r[1], r[2], r[3]);
            if (float.IsFinite(rotation.x) && float.IsFinite(rotation.y) && float.IsFinite(rotation.z) && float.IsFinite(rotation.w)
                && rotation.LengthSquared > 1e-8f)
                slot.GlobalRotation = (user != null ? user.LocalRotationToGlobal(rotation.Normalized) : rotation.Normalized).Normalized;
        }
    }

    private static DataTreeList Numbers(params float[] values)
    {
        var list = new DataTreeList();
        foreach (var value in values)
            list.Add(new DataTreeValue(value));
        return list;
    }

    private static float[]? Read(DataTreeList? list, int count)
    {
        if (list == null || list.Count < count)
            return null;
        var values = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (list[i] is not DataTreeValue { Value: System.IConvertible value } || value is string or bool)
                return null;
            values[i] = System.Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
            if (!float.IsFinite(values[i]))
                return null;
        }
        return values;
    }

    private static bool Finite(in float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
