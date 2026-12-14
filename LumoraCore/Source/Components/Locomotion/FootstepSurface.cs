// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion/Tagging")]
public sealed class FootstepSurface : Component
{
    public readonly SyncRefList<FootstepSoundSet> Sounds;

    public FootstepSurface()
    {
        Sounds = new SyncRefList<FootstepSoundSet>(this);
    }

    public FootstepSoundSet? CurrentSet
    {
        get
        {
            for (int i = 0; i < Sounds.Count; i++)
            {
                if (Sounds[i] is { IsDestroyed: false } set && set.Enabled.Value)
                    return set;
            }
            return null;
        }
    }
}
