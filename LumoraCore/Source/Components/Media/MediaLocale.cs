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
    public static LocaleText Back(int seconds) => "Media.Back".AsLocale("Back {0} seconds", seconds);
    public static LocaleText Forward(int seconds) => "Media.Forward".AsLocale("Forward {0} seconds", seconds);
    public static readonly LocaleText LoopOn = "Media.LoopOn".AsLocale("Loop is on");
    public static readonly LocaleText StopTip = "Media.StopTip".AsLocale("Stops and goes back to the start");
    public static readonly LocaleText TryAgain = "Media.TryAgain".AsLocale("Try again");
    public static readonly LocaleText Refused = "Media.Refused".AsLocale("You can't change this player in this world");

    public static readonly LocaleText Mine = "Media.Volume.Mine".AsLocale("Just for me");
    public static readonly LocaleText Room = "Media.Volume.Room".AsLocale("For everyone");
    public static readonly LocaleText MineTip = "Media.Volume.MineTip".AsLocale("Just for me: your own volume, nobody else hears a change");
    public static readonly LocaleText RoomTip = "Media.Volume.RoomTip".AsLocale("For everyone: the volume for the whole room");
    public static readonly LocaleText VolumeMine = "Media.Volume.SliderMine".AsLocale("Volume, just for me");
    public static readonly LocaleText VolumeRoom = "Media.Volume.SliderRoom".AsLocale("Volume, for everyone");
    public static readonly LocaleText RoomRefused = "Media.Volume.Refused".AsLocale("You can't change the room's volume in this world");
    public static readonly LocaleText MuteMine = "Media.Volume.MuteMine".AsLocale("Mute, just for me");
    public static readonly LocaleText MuteRoom = "Media.Volume.MuteRoom".AsLocale("Mute, for everyone");
    public static readonly LocaleText SoundMine = "Media.Volume.SoundMine".AsLocale("Sound back on, just for me");
    public static readonly LocaleText SoundRoom = "Media.Volume.SoundRoom".AsLocale("Sound back on, for everyone");

    public static readonly LocaleText FromHere = "AudioPlayer.FromHere".AsLocale("Sound comes from here, quieter further away");
    public static readonly LocaleText NoClip = "AudioPlayer.NoClip".AsLocale("No clip");
    public static readonly LocaleText AudioTitle = "AudioPlayer.Title".AsLocale("Audio Player");
    public static LocaleText CantPlay(string error) => "AudioPlayer.CantPlay".AsLocale("Can't play: {0}", error);
    public static readonly LocaleText CantPlayBadge = "AudioPlayer.CantPlayBadge".AsLocale("CAN'T PLAY");

    public static readonly LocaleText Live = "VideoPlayer.Live".AsLocale("LIVE");
    public static readonly LocaleText BackToLive = "VideoPlayer.BackToLive".AsLocale("Back to live");
    public static LocaleText BehindLive(string time) => "VideoPlayer.BehindLive".AsLocale("You are about {0} behind", time);
    public static readonly LocaleText AudioOnly = "VideoPlayer.AudioOnly".AsLocale("Audio only");
    public static readonly LocaleText Options = "VideoPlayer.Options".AsLocale("Options");
    public static readonly LocaleText Chat = "VideoPlayer.Chat".AsLocale("Chat");
    public static readonly LocaleText Nothing = "VideoPlayer.Nothing".AsLocale("Nothing playing yet");
    public static readonly LocaleText NothingHint = "VideoPlayer.NothingHint".AsLocale("Paste a link from YouTube, Twitch or any video file");
    public static readonly LocaleText PasteLink = "VideoPlayer.PasteLink".AsLocale("Play another link");
    public static readonly LocaleText Paste = "VideoPlayer.Paste".AsLocale("Paste");
    public static readonly LocaleText Load = "VideoPlayer.Load".AsLocale("Load");
    public static readonly LocaleText ClipboardEmpty = "VideoPlayer.ClipboardEmpty".AsLocale("There is nothing to paste, copy a link first");
    public static readonly LocaleText NotALink = "VideoPlayer.NotALink".AsLocale("That is not a link or a file path");
    public static readonly LocaleText StepLink = "VideoPlayer.StepLink".AsLocale("Looking up the link");
    public static readonly LocaleText StepFile = "VideoPlayer.StepFile".AsLocale("Getting the file");
    public static readonly LocaleText StepOpen = "VideoPlayer.StepOpen".AsLocale("Opening the video");

    public static readonly LocaleText Picture = "VideoOptions.Picture".AsLocale("Picture");
    public static readonly LocaleText Shape = "VideoOptions.Shape".AsLocale("Shape");
    public static readonly LocaleText Flat = "VideoPlayer.Flat".AsLocale("Flat");
    public static readonly LocaleText Stereo = "VideoOptions.Stereo".AsLocale("3D");
    public static readonly LocaleText SideBySide = "VideoOptions.SideBySide".AsLocale("Side by side");
    public static readonly LocaleText TopBottom = "VideoOptions.TopBottom".AsLocale("Top bottom");
    public static readonly LocaleText LeftEye = "VideoOptions.LeftEye".AsLocale("Left eye");
    public static readonly LocaleText LeftHalf = "VideoOptions.LeftHalf".AsLocale("Left half");
    public static readonly LocaleText RightHalf = "VideoOptions.RightHalf".AsLocale("Right half");
    public static readonly LocaleText TopHalf = "VideoOptions.TopHalf".AsLocale("Top half");
    public static readonly LocaleText BottomHalf = "VideoOptions.BottomHalf".AsLocale("Bottom half");
    public static readonly LocaleText OnlyYou = "VideoOptions.OnlyForYou".AsLocale("Only for you");
    public static readonly LocaleText OnlyYouTip = "VideoOptions.OnlyYou".AsLocale("What you pick here changes only what you see and hear.");
    public static readonly LocaleText Language = "VideoOptions.Language".AsLocale("Language");
    public static readonly LocaleText OneAudio = "VideoOptions.OneAudio".AsLocale("This video has one audio track.");
    public static readonly LocaleText OnlyOne = "VideoOptions.OnlyOne".AsLocale("Only one");
    public static readonly LocaleText Subtitles = "VideoOptions.Subtitles".AsLocale("Subtitles");
    public static readonly LocaleText NoSubtitles = "VideoOptions.NoSubtitles".AsLocale("This video has no subtitles.");
    public static readonly LocaleText NoneHere = "VideoOptions.NoneHere".AsLocale("None");
    public static readonly LocaleText Off = "VideoOptions.Off".AsLocale("Off");
    public static readonly LocaleText SoundFrom = "VideoOptions.SoundFrom".AsLocale("Sound comes from");
    public static readonly LocaleText Screen = "VideoOptions.Screen".AsLocale("Screen");
    public static readonly LocaleText AllAround = "VideoOptions.AllAround".AsLocale("All around");
    public static readonly LocaleText ScreenHint = "VideoOptions.ScreenHint".AsLocale("From the screen, quieter further away");
    public static readonly LocaleText AroundHint = "VideoOptions.AroundHint".AsLocale("The same level everywhere in the world");
    public static LocaleText WorldDefault(string which) => "VideoOptions.WorldDefault".AsLocale("World default: {0}", which);
    public static LocaleText Original(string name) => "VideoOptions.Original".AsLocale("{0} (original)", name);
    public static LocaleText Automatic(string name) => "VideoOptions.Automatic".AsLocale("{0} (automatic)", name);
    public static LocaleText Fetching(string name) => "VideoOptions.Loading".AsLocale("{0} (loading)", name);
    public static readonly LocaleText More = "VideoOptions.More".AsLocale("More");
    public static readonly LocaleText ShowStats = "VideoOptions.ShowStats".AsLocale("Show stats");
}
