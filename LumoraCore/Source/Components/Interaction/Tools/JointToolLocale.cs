// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

public static class JointToolLocale
{
    public static LocaleText Name(JointToolKind kind) => kind switch
    {
        JointToolKind.Slider => "Tools.Joint.Slider".AsLocale("Slider"),
        JointToolKind.Ball => "Tools.Joint.Ball".AsLocale("Ball"),
        JointToolKind.Fixed => "Tools.Joint.Fixed".AsLocale("Fixed"),
        JointToolKind.Distance => "Tools.Joint.Distance".AsLocale("Distance"),
        _ => "Tools.Joint.Hinge".AsLocale("Hinge"),
    };

    public static LocaleText Detail(JointToolKind kind) => kind switch
    {
        JointToolKind.Slider => "Tools.Joint.Slider.Detail".AsLocale("slides, like a drawer"),
        JointToolKind.Ball => "Tools.Joint.Ball.Detail".AsLocale("swings any way, like a lamp on a hook"),
        JointToolKind.Fixed => "Tools.Joint.Fixed.Detail".AsLocale("holds two things together"),
        JointToolKind.Distance => "Tools.Joint.Distance.Detail".AsLocale("keeps them close, like a rope"),
        _ => "Tools.Joint.Hinge.Detail".AsLocale("turns, like a door or a lid"),
    };

    public static LocaleText NameOf(PhysicsJoint joint) => joint switch
    {
        HingeJoint => Name(JointToolKind.Hinge),
        SliderJoint => Name(JointToolKind.Slider),
        BallJoint => Name(JointToolKind.Ball),
        FixedJoint => Name(JointToolKind.Fixed),
        DistanceJoint => Name(JointToolKind.Distance),
        _ => "Tools.Joint.SixAxis".AsLocale("Six axis"),
    };

    public static readonly LocaleText World = "Tools.Joint.World".AsLocale("the world");

    public static LocaleText Pick(string kind, string thing) => "Tools.Joint.Pick".AsLocale("{0}: press to pick {1}", kind, thing);

    public static LocaleText Does(JointToolKind kind, string thing) => kind switch
    {
        JointToolKind.Slider => "Tools.Joint.Does.Slider".AsLocale("{0} will slide along the arrow", thing),
        JointToolKind.Ball => "Tools.Joint.Does.Ball".AsLocale("{0} will swing from here", thing),
        JointToolKind.Fixed => "Tools.Joint.Does.Fixed".AsLocale("{0} will be held just as it is", thing),
        JointToolKind.Distance => "Tools.Joint.Does.Distance".AsLocale("{0} will stay this close", thing),
        _ => "Tools.Joint.Does.Hinge".AsLocale("{0} will turn round the arrow", thing),
    };

    public static LocaleText PressToJoin(string thing) => "Tools.Joint.PressToJoin".AsLocale("Press to join it to {0}", thing);
    public static readonly LocaleText SwapHint = "Tools.Joint.SwapHint".AsLocale("The second button swaps the arrow");
    public static readonly LocaleText SameThing = "Tools.Joint.SameThing".AsLocale("That is the same thing. Point at another, or at the world");
    public static LocaleText Joined(string kind, string a, string b) => "Tools.Joint.Joined".AsLocale("{0}: {1} and {2}", kind, a, b);
    public static readonly LocaleText JoinedHint = "Tools.Joint.JoinedHint".AsLocale("Its settings are in your menu");
    public static LocaleText NotYours(string thing) => "Tools.Joint.NotYours".AsLocale("{0} can't be joined", thing);

    public static readonly LocaleText SwapArrow = "Tools.Joint.SwapArrow".AsLocale("Swap Arrow");
    public static readonly LocaleText StartOver = "Tools.Joint.StartOver".AsLocale("Start Over");
    public static readonly LocaleText Settings = "Tools.Joint.Settings".AsLocale("Joint Settings");
    public static readonly LocaleText Remove = "Tools.Joint.Remove".AsLocale("Remove Joint");

    public static LocaleText CantMove(string thing) => "Tools.Joint.CantMove".AsLocale("{0} can't move yet", thing);
    public static readonly LocaleText GiveBody = "Tools.Joint.GiveBody".AsLocale("Let It Move");
    public static readonly LocaleText GiveBoth = "Tools.Joint.GiveBoth".AsLocale("Let Both Move");
    public static readonly LocaleText HoldHere = "Tools.Joint.HoldHere".AsLocale("Hold Here");
    public static LocaleText GiveBodyWeighs(string kilograms) => "Tools.Joint.GiveBody.Detail".AsLocale("adds a Rigid Body, about {0} kg", kilograms);
    public static LocaleText GiveBodyBox(string kilograms)
        => "Tools.Joint.GiveBody.Box".AsLocale("adds a Rigid Body, about {0} kg, and a box collider", kilograms);
    public static readonly LocaleText GiveBothDetail = "Tools.Joint.GiveBoth.Detail".AsLocale("a Rigid Body for each");
    public static LocaleText HoldHereDetail(string thing) => "Tools.Joint.HoldHere.Detail".AsLocale("{0} stays at this spot", thing);

    public static readonly LocaleText RefusedTitle = "Tools.Joint.Refused".AsLocale("Not joined");
    public static readonly LocaleText RefusedText = "Tools.Joint.Refused.Text".AsLocale("This world doesn't let you change that.");
}
