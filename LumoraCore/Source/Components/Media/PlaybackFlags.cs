// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Media;

namespace Lumora.Core.Components.Media;

[ComponentCategory("Media")]
public sealed class PlaybackFlags : Component
{
    [OldName("Source")]
    public readonly SyncRef<Component> Player;

    [OldName("IsPlaying")]
    public readonly FieldDrive<bool> Playing;
    [OldName("IsNotPlaying")]
    public readonly FieldDrive<bool> NotPlaying;
    [OldName("IsPaused")]
    public readonly FieldDrive<bool> Paused;
    [OldName("IsStopped")]
    public readonly FieldDrive<bool> Stopped;

    public IPlayable? Playable => Player.Target as IPlayable;

    public PlaybackFlags()
    {
        Player = new SyncRef<Component>(this);
        Playing = new FieldDrive<bool>(this) { LocalValueOnly = true };
        NotPlaying = new FieldDrive<bool>(this) { LocalValueOnly = true };
        Paused = new FieldDrive<bool>(this) { LocalValueOnly = true };
        Stopped = new FieldDrive<bool>(this) { LocalValueOnly = true };
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var playable = Playable;
        if (playable == null)
            return;

        bool playing = playable.IsPlaying;
        bool atStart = playable.Position == 0f;

        Playing.SetValue(playing);
        NotPlaying.SetValue(!playing);
        Paused.SetValue(!playing && !atStart);
        Stopped.SetValue(!playing && atStart);
    }
}
