// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Media;

// positions are seconds and normalised position is -1 for unknown length
// streaming length is infinite - xlinka
public interface IPlayable
{
    float Position { get; set; }
    float Speed { get; set; }
    double ClipLength { get; }
    bool IsStreaming { get; }
    bool IsPlaying { get; }
    bool IsFinished { get; }
    float NormalizedPosition { get; set; }
    bool Loop { get; set; }

    void Play();
    void Stop();
    void Pause();
    void Resume();
}

public enum PlaybackAction : byte
{
    None,
    Play,
    Resume,
    Pause,
    Stop,
    [OldName("ToggleResumePause")]
    PauseOrResume,
    [OldName("TogglePlayStop")]
    PlayOrStop,
    // toggles loop without moving the playhead
    ToggleLoop,
    EnableLoop,
    DisableLoop,
}
