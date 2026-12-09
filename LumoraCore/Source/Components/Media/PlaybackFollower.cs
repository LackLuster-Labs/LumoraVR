// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Media;

namespace Lumora.Core.Components.Media;

// only the user the follower sits under drives it otherwise the host
// a seek re-anchors and replicates so wait for drift dont send the bloody thing every frame - xlinka
[ComponentCategory("Media")]
public sealed class PlaybackFollower : Component
{
    [OldName("Source")]
    public readonly SyncRef<Component> Leader;
    [OldName("Target")]
    public readonly SyncRef<Component> Follower;

    [OldName("UseNormalizedPosition")]
    public readonly Sync<bool> ByFraction;
    [OldName("PositionOffset")]
    public readonly Sync<float> TimeOffset;
    [OldName("PositionRate")]
    public readonly Sync<float> TimeScale;

    public IPlayable? SourcePlayable => Leader.Target as IPlayable;
    public IPlayable? TargetPlayable => Follower.Target as IPlayable;

    private const float MaxDriftSeconds = 0.1f;
    private const float MaxDriftNormalized = 0.002f;

    public PlaybackFollower()
    {
        Leader = new SyncRef<Component>(this);
        Follower = new SyncRef<Component>(this);
        ByFraction = new Sync<bool>(this, false);
        TimeOffset = new Sync<float>(this, 0f);
        TimeScale = new Sync<float>(this, 1f);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var source = SourcePlayable;
        var target = TargetPlayable;
        if (source == null || target == null || ReferenceEquals(source, target) || !DrivesHere())
            return;

        if (source.IsPlaying)
        {
            if (!target.IsPlaying)
                target.Resume();
        }
        else if (target.IsPlaying)
        {
            target.Pause();
        }

        float rate = TimeScale.Value;
        bool normalized = ByFraction.Value;
        float position = (normalized ? source.NormalizedPosition : source.Position) * rate + TimeOffset.Value;

        if (normalized)
        {
            if (System.MathF.Abs(target.NormalizedPosition - position) > MaxDriftNormalized)
                target.NormalizedPosition = position;
        }
        else if (System.MathF.Abs(target.Position - position) > MaxDriftSeconds)
        {
            target.Position = position;
        }

        if (target.Loop != source.Loop)
            target.Loop = source.Loop;
        float speed = source.Speed * rate;
        if (target.Speed != speed)
            target.Speed = speed;
    }

    private bool DrivesHere()
    {
        var slot = Follower.Target?.Slot;
        if (slot?.ActiveUserRoot != null)
            return slot.IsUnderLocalUser;
        return World?.IsAuthority == true;
    }
}
