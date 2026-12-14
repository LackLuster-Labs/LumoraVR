// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class AvatarVoiceSource : UserRootPart
{
    [OldName("AudioSource")]
    public readonly SyncRef<Component> Source;

    public AvatarVoiceSource()
    {
        Source = new SyncRef<Component>(this);
    }
}
