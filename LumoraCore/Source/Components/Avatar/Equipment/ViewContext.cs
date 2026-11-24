// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// UserView = wearers own first person view, ExternalView = same screen from outside the head, third person or free
// cam
// Mirror, Portal, Camera = those captures on every machine, Any = all views at once
public enum ViewContext
{
    Any,

    UserView,

    Mirror,

    Camera,

    Portal,

    ExternalView,
}
