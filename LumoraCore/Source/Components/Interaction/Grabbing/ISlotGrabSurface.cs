// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Warden;

namespace Lumora.Core.Components;

public interface ISlotGrabSurface : IPermissionGrabSurface
{
    bool MovesSlotMember(Slot slot, IPermissionTarget member);
}
