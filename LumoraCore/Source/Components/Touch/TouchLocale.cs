// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Touch;

public static class TouchLocale
{
    public static readonly LocaleText StandUp = "Touch.Seat.StandUp".AsLocale("Stand up");

    public static readonly LocaleText Travel = "Inspector.Plunger.Travel".AsLocale("Travel");
    public static LocaleText TravelValue(float percent, float centimetres)
        => "Inspector.Plunger.TravelValue".AsLocale("{0:0}% of {1:0.#} cm", percent, centimetres);
    public static readonly LocaleText Thresholds = "Inspector.Plunger.Thresholds".AsLocale("Thresholds");
    public static LocaleText ThresholdsValue(float press, float release)
        => "Inspector.Plunger.ThresholdsValue".AsLocale("press {0:0}% / release {1:0}%", press, release);
    public static readonly LocaleText State = "Inspector.Plunger.State".AsLocale("State");
    public static readonly LocaleText Pressed = "Inspector.Plunger.Pressed".AsLocale("pressed");
    public static readonly LocaleText Latched = "Inspector.Plunger.Latched".AsLocale("latched");
    public static readonly LocaleText Hovered = "Inspector.Plunger.Hovered".AsLocale("hovered");
    public static readonly LocaleText Idle = "Inspector.Plunger.Idle".AsLocale("idle");
    public static readonly LocaleText Drive = "Inspector.Plunger.Drive".AsLocale("Drive");
    public static readonly LocaleText NotBound = "Inspector.Plunger.NotBound".AsLocale("not bound");
    public static LocaleText Driving(string slot) => "Inspector.Plunger.Driving".AsLocale("driving {0} position", slot);
    public static readonly LocaleText Rest = "Inspector.Plunger.Rest".AsLocale("Rest");
    public static readonly LocaleText Warning = "Inspector.Plunger.Warning".AsLocale("Warning");
    public static readonly LocaleText Chatter = "Inspector.Plunger.Chatter".AsLocale("release threshold is not below press, so the button will chatter");

    public static readonly LocaleText Kind = "Inspector.TouchProbe.Kind".AsLocale("Kind");
    public static readonly LocaleText Owner = "Inspector.TouchProbe.Owner".AsLocale("Owner");
    public static readonly LocaleText Unbound = "Inspector.TouchProbe.Unbound".AsLocale("unbound");
    public static LocaleText OwnerLocal(string name) => "Inspector.TouchProbe.OwnerLocal".AsLocale("{0} (local)", name);
    public static LocaleText OwnerRemote(string name) => "Inspector.TouchProbe.OwnerRemote".AsLocale("{0} (remote, idle)", name);
    public static readonly LocaleText Target = "Inspector.TouchProbe.Target".AsLocale("Target");
    public static LocaleText TargetOn(string component, string slot) => "Inspector.TouchProbe.TargetOn".AsLocale("{0} on {1}", component, slot);
    public static readonly LocaleText None = "Inspector.TouchProbe.None".AsLocale("none");
    public static readonly LocaleText Contacting = "Inspector.TouchProbe.Contacting".AsLocale("contacting");
    public static readonly LocaleText Hovering = "Inspector.TouchProbe.Hovering".AsLocale("hovering");
    public static readonly LocaleText Tip = "Inspector.TouchProbe.Tip".AsLocale("Tip");
    public static readonly LocaleText TipToSurface = "Inspector.TouchProbe.TipToSurface".AsLocale("Tip to surface");
    public static LocaleText Centimetres(float cm) => "Inspector.TouchProbe.Centimetres".AsLocale("{0:0.#} cm", cm);
}
