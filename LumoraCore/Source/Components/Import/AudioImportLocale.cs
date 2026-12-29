// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Import;

public static class AudioImportLocale
{
    public static readonly LocaleText Title = "AudioImport.Title".AsLocale("Audio Import");
    public static readonly LocaleText BringInAs = "AudioImport.BringInAs".AsLocale("BRING IN AS");
    public static readonly LocaleText Player = "AudioImport.Player".AsLocale("Player");
    public static readonly LocaleText PlayerDetail = "AudioImport.Player.Detail".AsLocale("A panel with play, seek, loop, 3D and volume.");
    public static readonly LocaleText Orb = "AudioImport.Orb".AsLocale("Clip orb");
    public static readonly LocaleText OrbDetail = "AudioImport.Orb.Detail".AsLocale("A small bead that carries the clip. Hold it over a sound field to drop the clip in.");
    public static readonly LocaleText HowItPlays = "AudioImport.HowItPlays".AsLocale("HOW IT PLAYS");
    public static readonly LocaleText Heard = "AudioImport.Heard".AsLocale("Heard");
    public static readonly LocaleText FromObject = "AudioImport.Heard.FromObject".AsLocale("From the object");
    public static readonly LocaleText Everywhere = "AudioImport.Heard.Everywhere".AsLocale("The same everywhere");
    public static readonly LocaleText CountsAs = "AudioImport.CountsAs".AsLocale("Counts as");
    public static readonly LocaleText CountsAsGuess = "AudioImport.CountsAs.Guess".AsLocale("Counts as (guess)");
    public static readonly LocaleText SoundEffect = "AudioImport.Kind.Effect".AsLocale("Sound effect");
    public static readonly LocaleText Music = "AudioImport.Kind.Music".AsLocale("Music");
    public static readonly LocaleText Loop = "AudioImport.Loop".AsLocale("Loop");
    public static readonly LocaleText PlayOnArrival = "AudioImport.PlayOnArrival".AsLocale("Play on arrival");
    public static readonly LocaleText Normalize = "AudioImport.Normalize".AsLocale("Normalize");
    public static readonly LocaleText Volume = "AudioImport.Volume".AsLocale("Volume");
    public static readonly LocaleText NoSound = "AudioImport.NoSound".AsLocale("No sound");
    public static readonly LocaleText OrbNote = "AudioImport.OrbNote".AsLocale("The orb only carries the clip; these shape the player.");
    public static readonly LocaleText NormalizeHint = "AudioImport.Hint.Normalize".AsLocale("Normalize raises the loudest peak to -1 dB as it lands, saved as a new WAV.");
    public static readonly LocaleText SpatialHint = "AudioImport.Hint.Spatial".AsLocale("Fades with distance from the panel.");
    public static readonly LocaleText FlatHint = "AudioImport.Hint.Flat".AsLocale("Heard at one level by everyone in the world.");
    public static readonly LocaleText NothingToImport = "AudioImport.NothingToImport".AsLocale("Nothing to import");
    public static LocaleText ImportPlayers(int count) => "AudioImport.ImportPlayers".AsLocale("{0, plural, one {Import player} other {Import # players}}", count);
    public static LocaleText ImportOrbs(int count) => "AudioImport.ImportOrbs".AsLocale("{0, plural, one {Import orb} other {Import # orbs}}", count);

    public static readonly LocaleText RemoteNote = "AudioImport.Note.Remote".AsLocale("A link: it plays from the web, so there is nothing here to draw.");
    public static LocaleText CantPlayNote(in LocaleText format) => "AudioImport.Note.CantPlay".AsLocale("{0} files can't be played here yet.", format);
    public static readonly LocaleText ReadingNote = "AudioImport.Note.Reading".AsLocale("Reading the clip...");
    public static readonly LocaleText TooLongNote = "AudioImport.Note.TooLong".AsLocale("Too long to draw; it imports all the same.");

    public static readonly LocaleText Audio = "AudioImport.Format.Audio".AsLocale("Audio");
    public static LocaleText MetaLink(in LocaleText format) => "AudioImport.Meta.Link".AsLocale("Link {0}", format);
    public static LocaleText MetaPeak(string time, int channels, float kHz, in LocaleText format, float peakDb)
        => "AudioImport.Meta.Peak".AsLocale("{0}  ·  {1, select, 1 {mono} 2 {stereo} other {{1} channels}}  ·  {2} kHz  ·  {3}  ·  peak {4:0.0} dB",
            time, channels, kHz, format, peakDb);
    public static LocaleText MetaSize(string time, int channels, float kHz, in LocaleText format, float megabytes)
        => "AudioImport.Meta.Size".AsLocale("{0}  ·  {1, select, 1 {mono} 2 {stereo} other {{1} channels}}  ·  {2} kHz  ·  {3}  ·  {4:0.0} MB",
            time, channels, kHz, format, megabytes);
    public static LocaleText MetaFileSize(in LocaleText format, float megabytes)
        => "AudioImport.Meta.FileSize".AsLocale("{0}  ·  {1:0.0} MB", format, megabytes);

    public static LocaleText NonePlayableOne(in LocaleText format)
        => "AudioImport.Status.NonePlayableOne".AsLocale("{0} files can't be played here yet. Bring it in as a raw file instead.", format);
    public static readonly LocaleText NonePlayable = "AudioImport.Status.NonePlayable".AsLocale("None of these can be played here yet. Bring them in as raw files instead.");
    public static LocaleText SomePlayable(int playable, int count)
        => "AudioImport.Status.SomePlayable".AsLocale("{0} of {1} can be played; the rest are left out (bring them in as raw files).", playable, count);
    public static readonly LocaleText ViaVideoAll = "AudioImport.ViaVideo.All".AsLocale("This comes in as a video player: it is not a format the sound clips here can read.");
    public static LocaleText ViaVideoSome(int videos, int count)
        => "AudioImport.ViaVideo.Some".AsLocale("{0} of {1} come in as video players: they are not a format the sound clips here can read.", videos, count);
    public static LocaleText ViaVideoNote(in LocaleText format)
        => "AudioImport.ViaVideo.Note".AsLocale("{0} plays through a video player here, so there is no shape to draw.", format);
    public static LocaleText Several(int count) => "AudioImport.Status.Several".AsLocale("{0} sounds, one set of choices for all of them.", count);

    public static readonly LocaleText Gone = "AudioImport.Problem.Gone".AsLocale("The file is gone.");
    public static LocaleText CantPlay(string reason) => "AudioImport.Problem.CantPlay".AsLocale("It can't be played: {0}", reason);
    public static LocaleText WontDecode(in LocaleText reason) => "AudioImport.Problem.WontDecode".AsLocale("It would not decode: {0}", reason);
    public static readonly LocaleText UnknownFormat = "AudioImport.Problem.UnknownFormat".AsLocale("unknown format.");
    public static LocaleText CantRead(string reason) => "AudioImport.Problem.CantRead".AsLocale("It could not be read: {0}", reason);
    public static readonly LocaleText NoneSupported = "AudioImport.NoneSupported".AsLocale(
        "None of these can be played here yet.\nUse \"As Raw File\" to drop the files into the world.");
}
