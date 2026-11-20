// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core.Media;

// Length = seconds, PositiveInfinity for a live stream. no video, 0x0 and the player shows its audio placeholder -xlinka
public sealed record VideoReadyInfo(
    double Length,
    int Width,
    int Height,
    bool HasAlpha,
    string PlaybackEngine,
    IReadOnlyList<VideoAudioTrack> AudioTracks,
    bool IsLive);

// Language is a tag like "en", "jpn" or "pt-BR", null when the file doesnt say
public sealed record VideoAudioTrack(int Index, string Name, int Channels, int SampleRate, string? Language = null);

// Automatic = a services own speech to text captions, not ones a person wrote
public sealed record VideoSubtitleTrack(int Index, string Name, string? Language, bool Automatic = false);

// -1 selects default audio or disables subtitles - xlinka
public sealed record VideoTrackState(
    IReadOnlyList<VideoAudioTrack> AudioTracks,
    int CurrentAudio,
    IReadOnlyList<VideoSubtitleTrack> SubtitleTracks,
    int CurrentSubtitle)
{
    public static readonly VideoTrackState Empty = new(Array.Empty<VideoAudioTrack>(), -1, Array.Empty<VideoSubtitleTrack>(), -1);
}

// fetch a listed caption URL only after the user selects it - xlinka
public sealed record VideoSubtitleSource(string Url, string? Language, string Name, bool Automatic);

// AudioLanguage selects the starting rendition - xlinka
public sealed record VideoSourceHints(string? AudioLanguage, IReadOnlyList<VideoSubtitleSource> Subtitles)
{
    public static readonly VideoSourceHints None = new(null, Array.Empty<VideoSubtitleSource>());
}

public enum VideoFilterMode : byte
{
    Point,
    Bilinear,
    Trilinear,
}

// browser cookies are read only after explicit user selection - xlinka
public enum CookiesBrowser : byte
{
    None,
    Chrome,
    Firefox,
    Edge,
    Brave,
    Chromium,
    Opera,
    Safari,
    Vivaldi,
}

// AudioLanguages = dubs to carry beside the original, every extra rendition costs the decoder a playlist fetch at open
public sealed record VideoServiceRequest(
    int? MaxWidth,
    int? MaxHeight,
    bool PreferAudioOnly,
    CookiesBrowser Cookies,
    IReadOnlyList<string>? AudioLanguages = null);

// Vcodec/Acodec are yt-dlp strings including none and IsLive includes scheduled premieres - xlinka
public sealed record VideoServiceResolution(
    Uri StreamUrl,
    string? Title,
    bool HasVideo,
    bool HasAudio,
    string? Vcodec,
    string? Acodec,
    int Width,
    int Height,
    bool IsLive,
    // separate audio rendition, decoded as a slave of the video stream - xlinka
    Uri? AudioStreamUrl = null,
    // the spoken language, every dub the service has including ones left out of the stream, and its caption files
    string? OriginalLanguage = null,
    IReadOnlyList<string>? AudioLanguages = null,
    IReadOnlyList<VideoSubtitleSource>? Subtitles = null);

public interface IVideoServiceResolver
{
    Task<VideoServiceResolution?> ResolveAsync(Uri url, VideoServiceRequest request, CancellationToken cancellationToken);
}

// set once by the runner before any world loads -xlinka
public static class MediaServices
{
    public static IVideoServiceResolver? VideoServiceResolver { get; set; }

    // the renderers own Ogg Theora player, local .ogv and .ogg only. anything else asked of it plays through libVLC
    public const string EngineNative = "Native";
    public const string EngineLibVlc = "libVLC";

    // group id of the audio renditions in the resolvers own HLS masters. libVLC names each one "<group> <NAME>" and
    // drops LANGUAGE on the bloody floor, so NAME carries the language tag and the decoder reads it back from there -xlinka
    public const string HlsAudioGroup = "audio";
}
