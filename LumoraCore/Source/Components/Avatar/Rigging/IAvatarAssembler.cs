// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

public interface IAvatarAssembler
{
    // host-built, replicated to all. body nodes, collider, locomotion, head output, avatar manager
    void BuildSharedScaffold(UserRoot user);
    // built by the OWNING peer in its own byte, hand tool rig + context menu. idempotent
    void BuildOwnedEquipment(UserRoot user);
    // both, for the host's own avatar
    void BuildAvatar(UserRoot user);
}
