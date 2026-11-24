// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;

namespace Lumora.Core.Components.Avatar;

// finger pose source for this user, found from any equipped hand via the user-root registry
// null when theres nothing to publish
[ComponentCategory("Users/Avatar/Hands")]
public class UserHandPoseInfo : UserRootComponent
{
    [OldName("FingerPoseSource")]
    public readonly SyncRef<IHandPoseSourceComponent> HandPoseSource = null!;
}
