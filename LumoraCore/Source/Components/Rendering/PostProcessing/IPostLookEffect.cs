// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// an effect component beside a PostProcessing or PostProcessingZone sets what it carries on that one's layer, leaving
// its null fields unset
public interface IPostLookEffect
{
    void Contribute(PostLookLayer layer);
}
