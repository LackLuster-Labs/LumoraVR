// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

public static class PhysicsGrabLocale
{
    public static readonly LocaleText NoBody = "PhysicsGrab.NoBody".AsLocale("Moves freely for now: this object has no Rigid Body. Add one and the hand pulls on it instead.");
    public static readonly LocaleText BodyElsewhere = "PhysicsGrab.BodyElsewhere".AsLocale("Moves freely for now: the Rigid Body is on another part. Put it on the same object as this Grabbable.");
    public static readonly LocaleText BodyOff = "PhysicsGrab.BodyOff".AsLocale("Moves freely for now: its Rigid Body is switched off.");
    public static readonly LocaleText Kinematic = "PhysicsGrab.Kinematic".AsLocale("Moves freely for now: IsKinematic is on at its Rigid Body, so nothing can pull on it.");
    public static LocaleText Lifts(string most, string own)
        => "PhysicsGrab.Lifts".AsLocale("Stops at walls and stays on its joints. One hand lifts up to {0} kg, this weighs {1} kg.", most, own);
    public static LocaleText TooHeavy(string most, string own)
        => "PhysicsGrab.TooHeavy".AsLocale("One hand lifts up to {0} kg and this weighs {1} kg, so it can only be dragged. Raise GrabForce or lower its Mass.", most, own);
    public static readonly LocaleText Setting = "Settings.Controls.PhysicsGrab".AsLocale("Use physics for what I grab");
    public static readonly LocaleText SettingHint = "Settings.Controls.PhysicsGrab.Hint".AsLocale("Things with a Rigid Body stop at walls and stay on their joints in your hand");
}
