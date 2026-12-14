// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class CurvesLocale
{
    public static readonly LocaleText Title = "Curves.Title".AsLocale("Curves");
    public static LocaleText TitleOf(in LocaleText source) => "Curves.Title.Of".AsLocale("Curves · {0}", source);

    public static readonly LocaleText Fit = "Curves.Tool.Fit".AsLocale("Fit");
    public static readonly LocaleText TimeOut = "Curves.Tool.TimeOut".AsLocale("Time −");
    public static readonly LocaleText TimeIn = "Curves.Tool.TimeIn".AsLocale("Time +");
    public static readonly LocaleText ValueOut = "Curves.Tool.ValueOut".AsLocale("Value −");
    public static readonly LocaleText ValueIn = "Curves.Tool.ValueIn".AsLocale("Value +");
    public static readonly LocaleText Snap = "Curves.Tool.Snap".AsLocale("Snap");
    public static readonly LocaleText Solo = "Curves.Tool.Solo".AsLocale("Solo");
    public static readonly LocaleText Preview = "Curves.Tool.Preview".AsLocale("Preview");
    public static readonly LocaleText Flat = "Curves.Tool.Flat".AsLocale("Flat");
    public static readonly LocaleText AddKey = "Curves.Tool.AddKey".AsLocale("Add key");
    public static readonly LocaleText Delete = "Curves.Tool.Delete".AsLocale("Delete");
    public static readonly LocaleText Hold = "Curves.Tool.Hold".AsLocale("Hold");
    public static readonly LocaleText Straight = "Curves.Tool.Straight".AsLocale("Straight");
    public static readonly LocaleText Smooth = "Curves.Tool.Smooth".AsLocale("Smooth");

    public static readonly LocaleText Tracks = "Curves.Tracks".AsLocale("TRACKS");
    public static readonly LocaleText NothingToShow = "Curves.Tracks.Nothing".AsLocale("nothing to show");
    public static readonly LocaleText NoTracks = "Curves.Tracks.None".AsLocale("no tracks");
    public static readonly LocaleText Loading = "Curves.Tracks.Loading".AsLocale("loading...");
    public static LocaleText MoreTracks(int count) => "Curves.Tracks.More".AsLocale(
        "{0, plural, one {# more track not listed} other {# more tracks not listed}}", count);
    public static LocaleText ReadOnlyTrack(string label) => "Curves.Track.ReadOnly".AsLocale("{0}  (read only)", label);
    public static readonly LocaleText TextKeys = "Curves.Track.TextKeys".AsLocale("text keys have no curve to draw");

    public static readonly LocaleText ChannelValue = "Curves.Channel.Value".AsLocale("Value");
    public static readonly LocaleText ChannelOn = "Curves.Channel.On".AsLocale("On");

    // channel names are data the colours and signatures key on, only the two words among them get a line
    public static LocaleText Channel(string name) => name switch
    {
        "Value" => ChannelValue,
        "On" => ChannelOn,
        _ => LocaleText.Plain(name),
    };

    public static readonly LocaleText KeyCaption = "Curves.Key.Caption".AsLocale("KEY");
    public static readonly LocaleText TimeCaption = "Curves.Key.Time".AsLocale("Time");
    public static readonly LocaleText ValueCaption = "Curves.Key.Value".AsLocale("Value");
    public static readonly LocaleText ShapeHold = "Curves.Key.Hold".AsLocale("hold");
    public static readonly LocaleText ShapeSmooth = "Curves.Key.Smooth".AsLocale("smooth");
    public static readonly LocaleText ShapeStraight = "Curves.Key.Straight".AsLocale("straight");
    public static LocaleText KeyOf(int key, int count, in LocaleText shape) => "Curves.Key.Of".AsLocale("{0} of {1} · {2}", key, count, shape);
    public static readonly LocaleText NoKeys = "Curves.Key.None".AsLocale("no keys · press twice in the graph to add one");
    public static LocaleText KeyCount(int count) => "Curves.Key.Count".AsLocale(
        "{0, plural, one {# key · press it to select it} other {# keys · press one to select it}}", count);

    public static readonly LocaleText RotationShapes = "Curves.Status.RotationShapes".AsLocale("rotation keys blend straight or hold");
    public static readonly LocaleText StraightOnly = "Curves.Status.StraightOnly".AsLocale("this curve only blends straight");
    public static readonly LocaleText NoAnimator = "Curves.Status.NoAnimator".AsLocale("no animator plays this clip");
    public static readonly LocaleText PreviewNeedsAnimator = "Curves.Status.PreviewNeedsAnimator".AsLocale("preview moves animators playing a clip");
    public static readonly LocaleText CurveGone = "Curves.Status.Gone".AsLocale("the curve is gone");
    public static readonly LocaleText NotACurve = "Curves.Status.NotCurve".AsLocale("this is not a curve");

    public static readonly LocaleText ClipUntitled = "Curves.Clip.Untitled".AsLocale("Clip");
    public static readonly LocaleText ClipLoading = "Curves.Clip.Loading".AsLocale("the clip is loading");
    public static readonly LocaleText ClipDriven = "Curves.Clip.Driven".AsLocale("the clip is driven by something else");
    public static readonly LocaleText ClipNotAllowed = "Curves.Clip.NotAllowed".AsLocale("you may not change this clip here");
    public static readonly LocaleText NoStore = "Curves.Clip.NoStore".AsLocale("there is no asset store to save into");
    public static readonly LocaleText Saving = "Curves.Clip.Saving".AsLocale("Saving...");
    public static readonly LocaleText NotStored = "Curves.Clip.NotStored".AsLocale("the clip could not be stored");
    public static readonly LocaleText ChangedWhileSaving = "Curves.Clip.Changed".AsLocale("the clip changed while saving; this edit was dropped");
    public static readonly LocaleText ChangeRefused = "Curves.Clip.Refused".AsLocale("the change was refused");
    public static readonly LocaleText Saved = "Curves.Clip.Saved".AsLocale("Saved");
    public static LocaleText SaveFailed(string why) => "Curves.Clip.Failed".AsLocale("saving failed: {0}", why);

    public static readonly LocaleText FieldGone = "Curves.Field.Gone".AsLocale("the field is gone");
    public static readonly LocaleText FieldHostConfigured = "Curves.Field.HostConfigured".AsLocale("host-configured, edit it in Session");
    public static readonly LocaleText FieldNotAllowed = "Curves.Field.NotAllowed".AsLocale("you may not change this field here");

    public static readonly LocaleText AvatarAnimations = "Curves.Imported.Title".AsLocale("Avatar animations");
    public static readonly LocaleText ImportedViewOnly = "Curves.Imported.ViewOnly".AsLocale("imported avatar animations are view only for now");
    public static readonly LocaleText ImportedLoading = "Curves.Imported.Loading".AsLocale("the avatar's animations are loading");
}
