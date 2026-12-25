// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// an effect component sits beside a PostProcessing or a PostProcessingZone and does nothing on its own slot. its
// fields start unset, an unset field leaves the look under it alone, so attaching one changes nothing - xlinka
public abstract class PostLookEffect : Component, IPostLookEffect
{
    public abstract void Contribute(PostLookLayer layer);

    public override void OnStart()
    {
        base.OnStart();
        PostLookResolver.TouchAnchors(Slot);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        PostLookResolver.TouchAnchors(Slot);
    }

    public override void OnDestroy()
    {
        var slot = Slot;
        base.OnDestroy();
        PostLookResolver.TouchAnchors(slot);
    }
}
