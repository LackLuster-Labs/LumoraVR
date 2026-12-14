// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Media;

public static class MediaLocale
{
    public static readonly LocaleText Play = "Media.Play".AsLocale("Play");
    public static readonly LocaleText Pause = "Media.Pause".AsLocale("Pause");
    public static readonly LocaleText Stop = "Media.Stop".AsLocale("Stop");
    public static readonly LocaleText Loop = "Media.Loop".AsLocale("Loop");
    public static readonly LocaleText Volume = "Media.Volume".AsLocale("Volume");
    public static readonly LocaleText Loading = "Media.Loading".AsLocale("LOADING...");

    public static readonly LocaleText NoClip = "AudioPlayer.NoClip".AsLocale("No clip");
    public static readonly LocaleText AudioTitle = "AudioPlayer.Title".AsLocale("Audio Player");
    public static LocaleText CantPlay(string error) => "AudioPlayer.CantPlay".AsLocale("Can't play: {0}", error);
    public static readonly LocaleText CantPlayBadge = "AudioPlayer.CantPlayBadge".AsLocale("CAN'T PLAY");

    public static readonly LocaleText NoVideo = "VideoPlayer.NoVideo".AsLocale("No video");
    public static readonly LocaleText Live = "VideoPlayer.Live".AsLocale("LIVE");
    public static readonly LocaleText AudioOnly = "VideoPlayer.AudioOnly".AsLocale("Audio only");
    public static readonly LocaleText SourceHint = "VideoPlayer.SourceHint".AsLocale("Paste a video URL or path");
    public static readonly LocaleText Load = "VideoPlayer.Load".AsLocale("Load");
    public static readonly LocaleText Flat = "VideoPlayer.Flat".AsLocale("Flat");
    public static readonly LocaleText Stereo = "VideoPlayer.Stereo".AsLocale("Stereo");
}
