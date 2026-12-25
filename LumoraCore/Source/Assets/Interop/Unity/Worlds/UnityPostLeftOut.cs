// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Unity;

// why a volume gets no slot, Merged = its grade went into the world's one with the other global volumes
internal enum UnityPostLeftOut
{
    None,
    Off,
    Unseen,
    Nothing,
    MeshShape,
    Merged,
}
