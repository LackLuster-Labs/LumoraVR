// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Avatar;

public static class AvatarStudioLocale
{
    public static readonly LocaleText Title = "AvatarStudio.Title".AsLocale("Avatar Studio");
    public static readonly LocaleText Looking = "AvatarStudio.Status.Looking".AsLocale("Looking for a model...");
    public static readonly LocaleText NoModel = "AvatarStudio.Status.NoModel".AsLocale("Put the head marker on a model,\nor on any object to wear it as a head.");
    public static readonly LocaleText Found = "AvatarStudio.Status.Found".AsLocale("Model found. Put the head marker\non its head to switch these on.");
    public static readonly LocaleText Ready = "AvatarStudio.Status.Ready".AsLocale("Ready: align what you need, then Create.");
    public static readonly LocaleText Rigless = "AvatarStudio.Status.Rigless".AsLocale("No rig here: what sits at each marker\nbecomes that part. Create when ready.");

    public static readonly LocaleText HeadSection = "AvatarStudio.Section.Head".AsLocale("HEAD");
    public static readonly LocaleText CenterHead = "AvatarStudio.CenterHead".AsLocale("Center Head");
    public static readonly LocaleText Forward = "AvatarStudio.Axis.Forward".AsLocale("Fwd");
    public static readonly LocaleText Up = "AvatarStudio.Axis.Up".AsLocale("Up");
    public static readonly LocaleText Right = "AvatarStudio.Axis.Right".AsLocale("Right");
    public static readonly LocaleText LimbsSection = "AvatarStudio.Section.Limbs".AsLocale("LIMBS");
    public static readonly LocaleText Hands = "AvatarStudio.Hands".AsLocale("Hands");
    public static readonly LocaleText Body = "AvatarStudio.Body".AsLocale("Body");
    public static readonly LocaleText FitPelvis = "AvatarStudio.FitPelvis".AsLocale("Fit Pelvis From Legs");
    public static readonly LocaleText AlignAll = "AvatarStudio.AlignAll".AsLocale("Align All");
    public static readonly LocaleText ShowBones = "AvatarStudio.ShowBones".AsLocale("Show Bones Used");
    public static readonly LocaleText AlignToolAnchors = "AvatarStudio.AlignToolAnchors".AsLocale("Align Tool Anchors");
    public static readonly LocaleText Create = "AvatarStudio.Create".AsLocale("Create Avatar");
    public static readonly LocaleText OptionsSection = "AvatarStudio.Section.Options".AsLocale("OPTIONS");

    public static readonly LocaleText MirrorEditing = "AvatarStudio.Option.Mirror".AsLocale("Mirror editing");
    public static readonly LocaleText CalibrateFeet = "AvatarStudio.Option.Feet".AsLocale("Calibrate feet");
    public static readonly LocaleText CalibratePelvis = "AvatarStudio.Option.Pelvis".AsLocale("Calibrate pelvis");
    public static readonly LocaleText SetupEyes = "AvatarStudio.Option.Eyes".AsLocale("Set up eyes");
    public static readonly LocaleText ShowDirections = "AvatarStudio.Option.Directions".AsLocale("Show directions");
    public static readonly LocaleText ShowToolAnchors = "AvatarStudio.Option.ToolAnchors".AsLocale("Show tool anchors");
    public static readonly LocaleText Quadruped = "AvatarStudio.Option.Quadruped".AsLocale("Quadruped");
    public static readonly LocaleText Taur = "AvatarStudio.Option.Taur".AsLocale("Taur");
    public static readonly LocaleText On = "Widget.Toggle.On".AsLocale("On");
    public static readonly LocaleText Off = "Widget.Toggle.Off".AsLocale("Off");

    public static readonly LocaleText SideLeft = "AvatarStudio.Marker.Left".AsLocale("Left");
    public static readonly LocaleText SideRight = "AvatarStudio.Marker.Right".AsLocale("Right");
    public static readonly LocaleText SideFront = "AvatarStudio.Marker.Front".AsLocale("Front");
    public static readonly LocaleText SideRear = "AvatarStudio.Marker.Rear".AsLocale("Rear");
    public static readonly LocaleText FrontLeft = "AvatarStudio.Marker.FrontLeft".AsLocale("FL");
    public static readonly LocaleText FrontRight = "AvatarStudio.Marker.FrontRight".AsLocale("FR");
    public static readonly LocaleText RearLeft = "AvatarStudio.Marker.RearLeft".AsLocale("RL");
    public static readonly LocaleText RearRight = "AvatarStudio.Marker.RearRight".AsLocale("RR");
}
