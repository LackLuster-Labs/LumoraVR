// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Media;

namespace Lumora.Core.Components.Media;

// keep the drive local playback already replicates broadcasting this doubles traffic and fights the other bloody machines
// with WriteBack hand writes pass FieldDrive.IsModificationAllowed so a value off the last write is a seek - xlinka
[ComponentCategory("Media")]
public sealed class PlaybackTimeDriver : Component
{
    [OldName("Source")]
    public readonly SyncRef<Component> Player;

    // 0..1 of the clip, not seconds. streams have no length, field holds -1
    [OldName("UseNormalizedPosition")]
    public readonly Sync<bool> ByFraction;

    // a hand edit on the target seeks the source, not overwritten
    public readonly Sync<bool> WriteBack;

    public readonly FieldDrive<float> Target;

    private float _lastWritten;
    private bool _hasWritten;

    // wide enough that a float round trip never reads as a hand edit, tight enough that a real scrub on a long clip still does
    private const float WriteBackEpsilon = 1e-4f;

    public IPlayable? Playable => Player.Target as IPlayable;

    public PlaybackTimeDriver()
    {
        Player = new SyncRef<Component>(this);
        ByFraction = new Sync<bool>(this, true);
        WriteBack = new Sync<bool>(this, false);
        Target = new FieldDrive<float>(this) { LocalValueOnly = true };
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var playable = Playable;
        if (playable == null || !Target.IsLinkValid)
            return;

        bool normalized = ByFraction.Value;

        // -1 (no length yet) clamped to 0 by the slider is not a hand edit
        if (WriteBack.Value && _hasWritten && _lastWritten >= 0f)
        {
            float current = Target.DrivenValue;
            if (System.Math.Abs(current - _lastWritten) > WriteBackEpsilon)
            {
                if (normalized)
                    playable.NormalizedPosition = current;
                else
                    playable.Position = current;
            }
        }

        float value = normalized ? playable.NormalizedPosition : playable.Position;
        Target.SetValue(value);
        _lastWritten = value;
        _hasWritten = true;
    }
}
