// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Hidden")]
public sealed class AvatarArrivalKit : Component
{
    public const string KitSlotName = "Avatar Arrival Kit";

    public AvatarArrivalMaterial? Material { get; private set; }
    public SphereMesh? Ball { get; private set; }
    public CapsuleMesh? Capsule { get; private set; }

    public override void OnStart()
    {
        base.OnStart();
        Build();
    }

    private void Build()
    {
        if (Slot == null || Material != null)
            return;

        Material = Slot.AttachComponent<AvatarArrivalMaterial>();

        // unit sizes, ball 1 m across, capsule 1 across and 2 long on Y
        // low segment count, soft glowing shapes and the rim term hides the facets
        Ball = Slot.AddSlot("Ball").AttachComponent<SphereMesh>();
        Ball.Radius.Value = 0.5f;
        Ball.Segments.Value = 20;
        Ball.Rings.Value = 12;

        Capsule = Slot.AddSlot("Capsule").AttachComponent<CapsuleMesh>();
        Capsule.Radius.Value = 0.5f;
        Capsule.Height.Value = 2f;
        Capsule.Segments.Value = 16;
        Capsule.Rings.Value = 6;
    }

    // find or build on a local slot under the world root, every peer builds its own, nothing replicates or saves
    public static AvatarArrivalKit? For(World? world)
    {
        var root = world?.RootSlot;
        if (root == null || root.IsDestroyed)
            return null;

        var slot = root.FindChild(KitSlotName, recursive: false);
        var kit = slot?.GetComponent<AvatarArrivalKit>();
        if (kit != null && !kit.IsDestroyed)
            return kit;

        slot?.Destroy();
        slot = root.AddLocalSlot(KitSlotName);
        slot.Persistent.Value = false;
        kit = slot.AttachComponent<AvatarArrivalKit>();
        kit.Build();
        return kit;
    }
}
