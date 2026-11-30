// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

#if GODOT_PC
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using LibVLCSharp.Shared;
using Lumora.Core.Localization;
using Lumora.Core.Media;

namespace Lumora.Godot.Hooks.Video;

// AUDIO AND SUBTITLE PICKS FOR ONE PLAYER
// picks land from any thread and only go to libVLC from Apply on the backends tick. libVLC's ES events just flag the
// lists dirty, calling back into the player from its own event thread is asking for a deadlock
// plain libVLC calls, no godot in here -xlinka
internal sealed class LibVlcTracks
{
    // a service caption file turns into a libVLC subtitle slave the first time someone picks it and has no ES id till
    // libVLC opens it, so the picker sees it at ExternalBase plus its place in the list
    public const int ExternalBase = 1 << 20;
    public const double ExternalTimeoutSeconds = 15.0;

    private const int Unset = int.MinValue;

    private volatile int _wantAudio = Unset;
    private volatile int _wantSubtitle = Unset;
    private volatile bool _dirty;
    private volatile bool _slavesLost;
    private string? _startLanguage;
    private bool _startApplied;
    private VideoTrackState _last = VideoTrackState.Empty;

    private VideoSubtitleSource[] _external = Array.Empty<VideoSubtitleSource>();
    private int[] _externalEs = Array.Empty<int>();
    private double[] _askedAt = Array.Empty<double>();
    private bool[] _failed = Array.Empty<bool>();
    private readonly ConcurrentQueue<int> _addedText = new();
    // text tracks the container already had when a slave was asked for, so one of those turning up late is never
    // taken for the slave
    private readonly HashSet<int> _textBeforeAsk = new();

    public VideoTrackState Current => _last;

    public bool NeedsApply
    {
        get
        {
            if (_dirty)
                return true;
            for (int i = 0; i < _askedAt.Length; i++)
            {
                if (_askedAt[i] > 0.0 && _externalEs[i] < 0 && !_failed[i])
                    return true;
            }
            return false;
        }
    }

    public void Reset(int? audio, int? subtitle, VideoSourceHints? hints)
    {
        _wantAudio = audio ?? Unset;
        _wantSubtitle = subtitle ?? Unset;
        _startLanguage = hints?.AudioLanguage;
        _startApplied = false;
        _external = hints?.Subtitles is { Count: > 0 } subtitles ? new List<VideoSubtitleSource>(subtitles).ToArray() : Array.Empty<VideoSubtitleSource>();
        _externalEs = new int[_external.Length];
        Array.Fill(_externalEs, -1);
        _askedAt = new double[_external.Length];
        _failed = new bool[_external.Length];
        _textBeforeAsk.Clear();
        while (_addedText.TryDequeue(out _)) { }
        _last = VideoTrackState.Empty;
        _dirty = true;
    }

    public void WantAudio(int? index)
    {
        _wantAudio = index ?? Unset;
        if (index != null)
            _startApplied = true;
        _dirty = true;
    }

    public void WantSubtitle(int? index)
    {
        _wantSubtitle = index ?? Unset;
        _dirty = true;
    }

    public void MarkDirty() => _dirty = true;

    // a restart opens a fresh input and the slaves went with the old one
    public void SlavesLost()
    {
        _slavesLost = true;
        _startApplied = _wantAudio != Unset;
        _dirty = true;
    }

    // libVLC thread
    public void EsAdded(TrackType type, int id)
    {
        if (type == TrackType.Text)
            _addedText.Enqueue(id);
        _dirty = true;
    }

    // returns the new state when it differs from the last one handed out, null otherwise
    public VideoTrackState? Apply(MediaPlayer player, Media media, double now)
    {
        _dirty = false;
        if (_slavesLost)
        {
            _slavesLost = false;
            Array.Fill(_externalEs, -1);
            Array.Clear(_askedAt);
            _textBeforeAsk.Clear();
            while (_addedText.TryDequeue(out _)) { }
        }
        MapAddedSubtitles();

        var audio = Audio(player, media);
        int currentAudio = player.AudioTrack;
        int wantAudio = _wantAudio;
        // a dub master holds the original plus a couple of dubs and libVLC starts on whichever rendition answered
        // last, bloody lottery, so the one asked for gets picked by hand once it turns up
        if (wantAudio == Unset && !_startApplied && _startLanguage != null)
        {
            foreach (var track in audio)
            {
                if (string.Equals(track.Language, _startLanguage, StringComparison.OrdinalIgnoreCase))
                {
                    wantAudio = track.Index;
                    _startApplied = true;
                    break;
                }
            }
        }
        if (wantAudio != Unset && wantAudio != currentAudio && audio.Exists(t => t.Index == wantAudio))
        {
            if (player.SetAudioTrack(wantAudio))
                currentAudio = wantAudio;
        }

        var embedded = Subtitles(player, media);
        var subtitles = new List<VideoSubtitleTrack>(embedded.Count + _external.Length);
        foreach (var track in embedded)
        {
            if (Array.IndexOf(_externalEs, track.Index) < 0)
                subtitles.Add(track);
        }
        for (int i = 0; i < _external.Length; i++)
        {
            if (!_failed[i])
                subtitles.Add(new VideoSubtitleTrack(ExternalBase + i, _external[i].Name, _external[i].Language, _external[i].Automatic));
        }

        int spu = player.Spu;
        int wantEs = -1;
        bool waiting = false;
        int wantSubtitle = _wantSubtitle;
        if (wantSubtitle != Unset)
        {
            int external = wantSubtitle - ExternalBase;
            if (external >= 0 && external < _external.Length)
            {
                if (_failed[external])
                {
                    _wantSubtitle = Unset;
                }
                else if (_externalEs[external] >= 0)
                {
                    wantEs = _externalEs[external];
                }
                else if (_askedAt[external] <= 0.0)
                {
                    // asked while the input is still opening and the slave lands before the containers own text
                    // tracks, so it waits for Playing, which marks the lists dirty again
                    waiting = true;
                    if (player.State is VLCState.Playing or VLCState.Paused)
                    {
                        _askedAt[external] = now;
                        foreach (var track in embedded)
                            _textBeforeAsk.Add(track.Index);
                        if (!player.AddSlave(MediaSlaveType.Subtitle, _external[external].Url, true))
                        {
                            _failed[external] = true;
                            _wantSubtitle = Unset;
                            waiting = false;
                            Lumora.Core.Logging.Logger.Warn($"LibVlcTracks: libVLC would not take the subtitles '{_external[external].Name}'");
                        }
                    }
                }
                else if (now - _askedAt[external] > ExternalTimeoutSeconds)
                {
                    _failed[external] = true;
                    _wantSubtitle = Unset;
                    Lumora.Core.Logging.Logger.Warn($"LibVlcTracks: subtitles '{_external[external].Name}' never turned up, gave up after {ExternalTimeoutSeconds:0} s");
                }
                else
                {
                    waiting = true;
                }
            }
            else if (embedded.Exists(t => t.Index == wantSubtitle))
            {
                wantEs = wantSubtitle;
            }
        }
        if (!waiting && spu != wantEs && player.SetSpu(wantEs))
            spu = wantEs;

        int currentSubtitle = spu;
        int mapped = spu < 0 ? -1 : Array.IndexOf(_externalEs, spu);
        if (mapped >= 0)
            currentSubtitle = ExternalBase + mapped;
        if (_failed.Length > 0)
        {
            // a failed one drops out of the list, dont keep naming it as playing
            subtitles.RemoveAll(t => t.Index >= ExternalBase && _failed[t.Index - ExternalBase]);
        }

        var state = new VideoTrackState(audio, currentAudio, subtitles, currentSubtitle);
        if (Same(state, _last))
            return null;
        _last = state;
        return state;
    }

    // a slave's text ES is the next one libVLC adds after the ask, oldest ask first
    private void MapAddedSubtitles()
    {
        while (_addedText.TryDequeue(out int id))
        {
            if (Array.IndexOf(_externalEs, id) >= 0 || _textBeforeAsk.Contains(id))
                continue;
            int oldest = -1;
            for (int i = 0; i < _askedAt.Length; i++)
            {
                if (_askedAt[i] > 0.0 && _externalEs[i] < 0 && !_failed[i] && (oldest < 0 || _askedAt[i] < _askedAt[oldest]))
                    oldest = i;
            }
            if (oldest >= 0)
                _externalEs[oldest] = id;
        }
    }

    private static bool Same(VideoTrackState a, VideoTrackState b)
    {
        if (a.CurrentAudio != b.CurrentAudio || a.CurrentSubtitle != b.CurrentSubtitle
            || a.AudioTracks.Count != b.AudioTracks.Count || a.SubtitleTracks.Count != b.SubtitleTracks.Count)
            return false;
        for (int i = 0; i < a.AudioTracks.Count; i++)
        {
            if (!Equals(a.AudioTracks[i], b.AudioTracks[i]))
                return false;
        }
        for (int i = 0; i < a.SubtitleTracks.Count; i++)
        {
            if (!Equals(a.SubtitleTracks[i], b.SubtitleTracks[i]))
                return false;
        }
        return true;
    }

    // LISTS

    public static List<VideoAudioTrack> Audio(MediaPlayer player, Media media)
    {
        var result = new List<VideoAudioTrack>();
        var descriptions = player.AudioTrackDescription;
        if (descriptions == null)
            return result;
        var tracks = media.Tracks;
        foreach (var description in descriptions)
        {
            // libVLC always lists a fake "Disable" at id -1, not a track
            if (description.Id < 0)
                continue;
            int channels = 0;
            int rate = 0;
            string? code = null;
            string? title = null;
            if (tracks != null)
            {
                foreach (var track in tracks)
                {
                    if (track.TrackType != TrackType.Audio || track.Id != description.Id)
                        continue;
                    channels = (int)track.Data.Audio.Channels;
                    rate = (int)track.Data.Audio.Rate;
                    code = track.Language;
                    title = track.Description;
                    break;
                }
            }
            result.Add(new VideoAudioTrack(description.Id, NameOf(description.Name, title, description.Id), channels, rate,
                LanguageOf(code, description.Name)));
        }
        return result;
    }

    public static List<VideoSubtitleTrack> Subtitles(MediaPlayer player, Media media)
    {
        var result = new List<VideoSubtitleTrack>();
        var descriptions = player.SpuDescription;
        if (descriptions == null)
            return result;
        var tracks = media.Tracks;
        foreach (var description in descriptions)
        {
            if (description.Id < 0)
                continue;
            string? code = null;
            string? title = null;
            if (tracks != null)
            {
                foreach (var track in tracks)
                {
                    if (track.TrackType != TrackType.Text || track.Id != description.Id)
                        continue;
                    code = track.Language;
                    title = track.Description;
                    break;
                }
            }
            result.Add(new VideoSubtitleTrack(description.Id, NameOf(description.Name, title, description.Id), LanguageOf(code, description.Name)));
        }
        return result;
    }

    // the containers own title if it has one, else libVLC's description with its language bracket cut off
    public static string NameOf(string? described, string? title, int id)
    {
        if (!string.IsNullOrWhiteSpace(title))
            return title!.Trim();
        if (string.IsNullOrWhiteSpace(described))
            return "VideoOptions.Track".AsLocale("Track {0}", id).Resolve();
        string name = described!;
        int bracket = name.LastIndexOf(" - [", StringComparison.Ordinal);
        if (bracket > 0 && name.EndsWith("]", StringComparison.Ordinal))
            name = name.Substring(0, bracket);
        return name.Trim();
    }

    // "und" and "??" are libVLC for dunno. a rendition from our own master has no code at all, its language rides in
    // the name after the group id
    public static string? LanguageOf(string? code, string? described)
    {
        string? tag = string.IsNullOrWhiteSpace(code) ? null : code!.Trim();
        string prefix = MediaServices.HlsAudioGroup + " ";
        if (tag == null && described != null && described.StartsWith(prefix, StringComparison.Ordinal))
        {
            string named = described.Substring(prefix.Length).Trim();
            if (LooksLikeTag(named))
                tag = named;
        }
        return tag is null or "und" or "??" or "unk" or "mis" or "zxx" ? null : tag;
    }

    private static bool LooksLikeTag(string tag)
    {
        if (tag.Length < 2 || tag.Length > 16 || !char.IsAsciiLetter(tag[0]))
            return false;
        foreach (char c in tag)
        {
            if (c != '-' && !char.IsAsciiLetterOrDigit(c))
                return false;
        }
        return true;
    }
}
#endif
