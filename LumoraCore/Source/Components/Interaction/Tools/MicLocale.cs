// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Audio;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

public static class MicLocale
{
    public static readonly LocaleText NoMicTitle = LocaleText.Keyed("Tools.Mic.NoMic.Title", "No microphone");
    public static readonly LocaleText NoMicText = LocaleText.Keyed("Tools.Mic.NoMic.Text", "There is no microphone to record from. Plug one in and pick it in Settings, Audio, Microphone.");
    public static readonly LocaleText NoSpawnTitle = LocaleText.Keyed("Tools.Mic.NoSpawn.Title", "Can't record here");
    public static readonly LocaleText NoSpawnText = LocaleText.Keyed("Tools.Mic.NoSpawn.Text", "This world doesn't let you put things in it, so a recording would have nowhere to go.");
    public static readonly LocaleText MutedTitle = LocaleText.Keyed("Tools.Mic.Muted.Title", "Nothing recorded");
    public static readonly LocaleText MutedText = LocaleText.Keyed("Tools.Mic.Muted.Text", "Your microphone was muted or whispering the whole time. Unmute to record from the desktop.");
    public static readonly LocaleText FailedTitle = LocaleText.Keyed("Tools.Mic.Failed.Title", "Recording not saved");
    public static readonly LocaleText LimitTitle = LocaleText.Keyed("Tools.Mic.Limit.Title", "Recording stopped");
    public static LocaleText LimitText(int minutes) => LocaleText.Keyed("Tools.Mic.Limit.Text", "A recording runs {0} minutes at most. It's in front of you.", minutes);

    public static LocaleText RecordingName(string who, string when) => LocaleText.Keyed("Tools.Mic.RecordingName", "Recording by {0}, {1}", who, when);

    public static readonly LocaleText Format = LocaleText.Keyed("Tools.Mic.Format", "Format");
    public static readonly LocaleText Press = LocaleText.Keyed("Tools.Mic.Press", "Button");
    public static readonly LocaleText Signal = LocaleText.Keyed("Tools.Mic.Signal", "Sound");

    public static LocaleText FormatName(RecordingFormat format) => format switch
    {
        RecordingFormat.Wav => LocaleText.Keyed("Tools.Mic.Format.Wav", "WAV"),
        _ => LocaleText.Keyed("Tools.Mic.Format.Opus", "Opus"),
    };

    public static LocaleText FormatDetail(RecordingFormat format) => format switch
    {
        RecordingFormat.Wav => LocaleText.Keyed("Tools.Mic.Format.WavDetail", "uncompressed file"),
        _ => LocaleText.Keyed("Tools.Mic.Format.OpusDetail", "small file"),
    };

    public static LocaleText PressName(MicPress press) => press switch
    {
        MicPress.Toggle => LocaleText.Keyed("Tools.Mic.Press.Toggle", "Toggle"),
        _ => LocaleText.Keyed("Tools.Mic.Press.Hold", "Hold"),
    };

    public static LocaleText PressDetail(MicPress press) => press switch
    {
        MicPress.Toggle => LocaleText.Keyed("Tools.Mic.Press.ToggleDetail", "press to start, again to stop"),
        _ => LocaleText.Keyed("Tools.Mic.Press.HoldDetail", "records while held"),
    };

    public static LocaleText SignalName(MicSignal signal) => signal switch
    {
        MicSignal.Raw => LocaleText.Keyed("Tools.Mic.Signal.Raw", "Raw"),
        _ => LocaleText.Keyed("Tools.Mic.Signal.Voice", "Voice"),
    };

    public static LocaleText SignalDetail(MicSignal signal) => signal switch
    {
        MicSignal.Raw => LocaleText.Keyed("Tools.Mic.Signal.RawDetail", "the device as it is"),
        _ => LocaleText.Keyed("Tools.Mic.Signal.VoiceDetail", "cleaned up like voice chat"),
    };
}
