// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Import;

public enum AssetClass
{
    Unknown,
    Folder,
    Texture,
    Model,
    PointCloud,
    Video,
    Audio,
    Font,
    Subtitle,
    Animation,
    Object,
    Text,
    Document,
    Volume,
    Cubemap,
    Special,
    Shader,
    Package,
    // a saved web link, .url and the like, read for its address
    Link,
}
