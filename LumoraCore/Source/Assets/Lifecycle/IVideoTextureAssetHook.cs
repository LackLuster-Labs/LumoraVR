// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Media;

namespace Lumora.Core.Assets;

// core never drives the decoder clock, state goes over each frame and the decoder seeks past the drift tolerance
// events fire from decoder threads so the asset re-posts to the world -xlinka
public interface IVideoTextureAssetHook : ITextureAssetHook
{
    // forceEngine null = automatic. isLive = no position to chase, reported length is a sliding DVR window, untrusted
    // audioSource = second URL when picture and sound come as separate streams. maxWidth/maxHeight 0 = no cap
    void Load(string source, string? audioSource, string? forceEngine, string? mime, int? audioTrackIndex, bool isStream, bool isLive, int maxWidth, int maxHeight, VideoSourceHints? hints);

    void UpdateState(bool play, bool loop, double position, float speed);

    void SetVolume(float volume);
    void SetAudioTrack(int? index);
    // null = off
    void SetSubtitleTrack(int? index);
    void SetAudioSink(IVideoAudioSink? sink);
    void SetTextureProperties(VideoFilterMode filter, int anisotropicLevel, TextureWrapMode wrapU, TextureWrapMode wrapV);

    // seconds the decoder is ahead (+) or behind (-) the core's requested position, last frame
    float CurrentClockError { get; }

    VideoStats Stats { get; }

    event Action<VideoReadyInfo> Ready;
    event Action<VideoTrackState> TracksChanged;
    event Action TextureChanged;
    event Action<string> Failed;
}
