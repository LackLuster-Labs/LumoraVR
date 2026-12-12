// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class AudioListener : Component
{
    public readonly SyncRef<User> ActiveUser;

    // run in order on this listener's mix, before any zone reverb. a disabled or missing entry is skipped until back
    public readonly SyncRefList<AudioEffect> Effects;

    public readonly Sync<bool> Streaming;

    public bool SuspendedHere { get; set; }

    internal AudioListenerVoice? Voice;
    internal float3 LastPosition;
    internal float3 Velocity;
    internal float StillFor;
    internal bool HasLastPosition;
    internal floatQ LastRotation = floatQ.Identity;
    // the screen's third person or free camera lens stands in for the slot this frame, see WorldAudioManager
    internal bool HearsFromCamera;
    internal bool BoundToDevice;
    internal bool BoundToStream;
    internal bool InManager;

    // last chain pushed to the voice and the zone reverbs on this ear, local only
    internal readonly List<IAudioDspFilter> PushedEffects = new();
    internal readonly List<WorldAudioManager.ZoneVoice> ZoneVoices = new();

    // the chains of the speaker pairs past the front one, while this ear plays on more than two speakers
    internal List<IAudioDspFilter>?[]? PushedPairs;

    public AudioListener()
    {
        ActiveUser = new SyncRef<User>(this);
        Effects = new SyncRefList<AudioEffect>(this);
        Streaming = new Sync<bool>(this, false);
    }

    public bool IsLocalUserOutput
    {
        get
        {
            var user = ActiveUser.Target;
            return user != null && ReferenceEquals(user, World?.LocalUser);
        }
    }

    public bool ShouldBeActive
    {
        get
        {
            if (IsDestroyed || !Enabled.Value || SuspendedHere || Slot == null || !Slot.IsActive)
                return false;
            return ActiveUser.Target == null || IsLocalUserOutput;
        }
    }

    public bool IsRegistered => Voice != null;

    // filters the local mixer runs for this ear, own effects then zones, 0 while not rendering here
    public int ActiveEffectCount => PushedEffects.Count;

    public override void OnStart()
    {
        base.OnStart();
        World?.Audio?.RegisterListener(this);
    }

    public override void OnDestroy()
    {
        World?.Audio?.UnregisterListener(this);
        base.OnDestroy();
    }
}
