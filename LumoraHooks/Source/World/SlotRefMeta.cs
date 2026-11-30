// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;

namespace Lumora.Godot.Hooks;

// physics node -> slot RefID as node meta. long value under a cached StringName key, read on every physics hit for
// every node up the chain
// a string key, decimal string value and parse would be three allocations a node -xlinka
internal static class SlotRefMeta
{
    private static readonly StringName Key = "LumoraSlotRef";

    // GetMeta default, without one Godot moans with an error for a node missing the tag
    private static readonly Variant Missing = false;

    public static void Tag(Node node, RefID id) => node.SetMeta(Key, unchecked((long)(ulong)id));

    public static bool TryRead(Node node, out RefID id)
    {
        var value = node.GetMeta(Key, Missing);
        if (value.VariantType == Variant.Type.Int)
        {
            id = new RefID(unchecked((ulong)value.AsInt64()));
            return true;
        }
        id = default;
        return false;
    }
}
