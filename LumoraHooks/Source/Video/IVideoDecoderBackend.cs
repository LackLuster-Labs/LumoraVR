// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core.Media;

namespace Lumora.Godot.Hooks.Video;

// main thread only, inside the backends Tick. width and height are visible size, planes can be bigger
// planar 4:2:0, one R8 texture, pitch x (lumaLines + chromaLines), luma rows then chroma with U left, V right
public interface IVideoFrameTarget
{
    // seconds between frames, read once a tick. below zero none since its not visible, zero every decoded frame
    // a backend uploading off the main thread paces itself by this, sound is never paced
    double FrameInterval { get; }

    // texture already on the GPU. the target owns it from here and frees it once a newer one replaces it
    void PresentPlanes(Rid texture, int width, int height, int pitch, int lumaLines, int chromaLines);

    // same planes in memory for when the device cant take them off the main thread. the target copies out before returning
    void SubmitPlanes(ReadOnlySpan<byte> planes, int width, int height, int pitch, int lumaLines, int chromaLines);

    // for a backend with its own godot texture reading it back into ours is wasted time. has to be the same object
    // for the backends lifetime
    void PresentTexture(Texture2D? texture, int width, int height);
}

// picked per Load, driven from the main thread. the decoder runs on any threads it wants and only publishes through Tick -xlinka
public interface IVideoDecoderBackend : IDisposable
{
    // MediaServices.EngineNative / MediaServices.EngineLibVlc
    string EngineName { get; }

    // seconds, ahead (+) or behind (-) the position last requested by the core
    float CurrentClockError { get; }

    VideoStats Stats { get; }

    event Action<VideoReadyInfo>? Ready;
    event Action<string>? Failed;
    // main thread, from Tick
    event Action<VideoTrackState>? TracksChanged;

    void Open(string source, string? audioSource, int? audioTrackIndex, int? subtitleTrackIndex, bool isStream, bool isLive, int maxWidth, int maxHeight, VideoSourceHints hints);

    void UpdateState(bool play, bool loop, double position, float speed);

    void SetVolume(float volume);
    void SetAudioTrack(int? index);
    void SetSubtitleTrack(int? index);
    void SetAudioSink(IVideoAudioSink? sink);

    // main thread, once per frame. only path touching scene objects, device textures can be made on backend threads
    void Tick(IVideoFrameTarget target);

    void Stop();
}
