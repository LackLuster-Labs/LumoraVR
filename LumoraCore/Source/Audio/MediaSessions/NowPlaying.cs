// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;

namespace Lumora.Core.Audio;

public sealed class NowPlaying
{
    public NowPlaying(MediaSessionState state, byte[]? cover, ImageEncoding coverEncoding, string? coverHash)
    {
        Title = state.Title;
        Artist = state.Artist;
        Album = state.Album;
        Playing = state.Playing;
        CanPlayPause = state.CanPlayPause;
        CanNext = state.CanNext;
        CanPrevious = state.CanPrevious;
        Cover = cover;
        CoverEncoding = coverEncoding;
        CoverHash = cover != null ? coverHash : null;
    }

    public string Title { get; }
    public string Artist { get; }
    public string Album { get; }
    public bool Playing { get; }
    public bool CanPlayPause { get; }
    public bool CanNext { get; }
    public bool CanPrevious { get; }
    public byte[]? Cover { get; }
    public ImageEncoding CoverEncoding { get; }
    public string? CoverHash { get; }

    public bool SameAs(NowPlaying? other)
        => other != null
           && string.Equals(Title, other.Title, StringComparison.Ordinal)
           && string.Equals(Artist, other.Artist, StringComparison.Ordinal)
           && string.Equals(Album, other.Album, StringComparison.Ordinal)
           && Playing == other.Playing
           && CanPlayPause == other.CanPlayPause
           && CanNext == other.CanNext
           && CanPrevious == other.CanPrevious
           && string.Equals(CoverHash, other.CoverHash, StringComparison.Ordinal);
}
