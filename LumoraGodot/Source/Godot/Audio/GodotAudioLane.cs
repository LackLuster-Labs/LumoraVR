// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot;

// the one thread that talks to the audio server where the driver lock can bite. capture polls every few ms between
// jobs, about as often as a frame, and the frame never waits on any of it -xlinka
public static class GodotAudioLane
{
    private const int PollMs = 4;

    public static AudioPlatformLane Lane { get; } = Make();

    private static AudioPlatformLane Make()
    {
        var lane = new AudioPlatformLane("Lumora Audio Platform", PollMs);
        lane.Slow += ms => LumoraLogger.Log($"GodotAudioLane: an audio server call took {ms:F0} ms on the audio lane, off the frame");
        lane.Failed += ex => LumoraLogger.Warn($"GodotAudioLane: an audio server call threw: {ex.Message}");
        return lane;
    }
}
