// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction")]
[UserspaceOnly]
public sealed class UserspaceViewMirror : Component
{
    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);

        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        var root = focused?.LocalUser?.Root;
        if (root?.Slot == null || root.Slot.IsDestroyed) return;
        var at = root.Slot.GlobalPosition;
        var turn = root.Slot.GlobalRotation;
        // a root nowhere to stand is about to be built again, at 1e33 there isnt a float of precision left for the dash
        // or a beam so hold the last pose till the new body turns up
        if (!UserRoot.CanStand(at, turn)) return;

        // engine-driven positioning in a local overlay world not a user edit, so bypass permissions and the per-frame
        // writes never trip a denial -xlinka
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        Slot.GlobalPosition = at;
        Slot.GlobalRotation = turn;
        // hands come from tracked poses at any slot size but the beam tip under them doesnt
        // at size 1 a small users dash beam leaves from past their hand and a big ones from inside it, in world mm.
        // at the users size it leaves from the hands beam tip at the same thickness -xlinka
        var size = float3.One * PanelPlacement.UserspaceScale();
        if (Slot.GlobalScale != size)
            Slot.GlobalScale = size;
    }
}
