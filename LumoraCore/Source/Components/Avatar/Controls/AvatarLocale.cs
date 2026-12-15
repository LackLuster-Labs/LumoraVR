// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Avatar;

public static class AvatarLocale
{
    public static readonly LocaleText Equip = "Avatar.Equip".AsLocale("Equip Avatar");
    public static readonly LocaleText EquipQuestion = "Avatar.EquipQuestion".AsLocale("Equip Avatar?");
    public static readonly LocaleText Sit = "Avatar.Seat.Sit".AsLocale("Sit");

    public static readonly LocaleText Occupant = "Inspector.Seat.Occupant".AsLocale("Occupant");
    public static readonly LocaleText Empty = "Inspector.Seat.Empty".AsLocale("empty");
    public static readonly LocaleText HostRuling = "Inspector.Seat.HostRuling".AsLocale("Host ruling");
    public static readonly LocaleText None = "Inspector.Asset.None".AsLocale("none");
    public static readonly LocaleText Unnamed = "Inspector.Seat.Unnamed".AsLocale("unnamed");
    public static readonly LocaleText LocalUser = "Inspector.Seat.LocalUser".AsLocale("Local user");
    public static readonly LocaleText Seated = "Inspector.Seat.Seated".AsLocale("seated");
    public static readonly LocaleText NotSeated = "Inspector.Seat.NotSeated".AsLocale("not seated");
    public static readonly LocaleText Restore = "Inspector.Seat.Restore".AsLocale("Restore");
    public static readonly LocaleText RestoreNode = "Inspector.Seat.RestoreNode".AsLocale("Restore node");
    public static readonly LocaleText Space = "Inspector.Seat.Space".AsLocale("Space");
    public static readonly LocaleText ScaleClamp = "Inspector.Seat.ScaleClamp".AsLocale("Scale clamp");
    public static readonly LocaleText AllowList = "Inspector.Seat.AllowList".AsLocale("Allow list");
    public static readonly LocaleText Anyone = "Inspector.Seat.Anyone".AsLocale("anyone");
    public static LocaleText Users(int count) => "Inspector.Seat.Users".AsLocale("{0, plural, one {# user} other {# users}}", count);

    public static readonly LocaleText NeedsHeadset = "Calibration.Trackers.NeedsHeadset".AsLocale("Needs a headset");
    public static readonly LocaleText NeedsTracker = "Calibration.Trackers.NeedsTracker".AsLocale("Connect a tracker first");
    public static readonly LocaleText TrackersSwitchedOff = "Calibration.Trackers.SwitchedOff".AsLocale("All your trackers are switched off. Switch one on under Settings, Devices");
    public static readonly LocaleText TrackersNotShared = "Calibration.Trackers.NotShared".AsLocale("No trackers here. Your VR runtime doesn't hand trackers to games");
    public static LocaleText TrackersWithoutRole(int count) => "Calibration.Trackers.NoRole".AsLocale("{0, plural, one {# tracker has no role, so your VR runtime keeps it from games} other {# trackers have no role, so your VR runtime keeps them from games}}. Give each one a role, in SteamVR under Settings, Controllers, Manage Trackers", count);
    public static readonly LocaleText NeedsHumanoid = "Calibration.Trackers.NeedsHumanoid".AsLocale("Needs a humanoid avatar");
    public static readonly LocaleText Instructions = "Calibration.Trackers.Instructions".AsLocale("Stand in a T-pose, feet under your hips.\nBlue: left. Red: right. Line up the hand balls.\nRelease, then pull both triggers. Menu: Cancel Calibration");
    public static readonly LocaleText HoldStill = "Calibration.Trackers.HoldStill".AsLocale("Hold the T-pose steady, then release and pull both triggers again.");
    public static readonly LocaleText TrackingLost = "Calibration.Trackers.TrackingLost".AsLocale("Headset tracking lost. Wait for tracking, then try again.");
    public static readonly LocaleText StandUp = "Calibration.Trackers.StandUp".AsLocale("Leave your seat before calibrating.");
    public static readonly LocaleText NothingLinedUp = "Calibration.Trackers.NothingLinedUp".AsLocale("Nothing lined up, try again");
    public static readonly LocaleText AlreadyCalibrating = "Calibration.Trackers.Already".AsLocale("Already calibrating");
    public static LocaleText JointsSet(string joints) => "Calibration.Trackers.JointsSet".AsLocale("{0} set", joints);
    public static LocaleText NotUsed(string parts) => "Calibration.Trackers.NotUsed".AsLocale("Not used: {0}", parts);
    public static LocaleText NotLinedUp(int count) => "Calibration.Trackers.NotLinedUp".AsLocale("{0, plural, one {# tracker not lined up, left unused} other {# trackers not lined up, left unused}}", count);
    public static LocaleText NotSeen(int count) => "Calibration.Trackers.NotSeen".AsLocale("{0, plural, one {# tracker out of sight, kept as it was} other {# trackers out of sight, kept as they were}}", count);
    public static readonly LocaleText OneFoot = "Calibration.Trackers.OneFoot".AsLocale("Feet only follow when both feet have a tracker");

    public static readonly LocaleText Hips = "Calibration.Joint.Hips".AsLocale("Hips");
    public static readonly LocaleText Chest = "Calibration.Joint.Chest".AsLocale("Chest");
    public static readonly LocaleText LeftFoot = "Calibration.Joint.LeftFoot".AsLocale("Left Foot");
    public static readonly LocaleText RightFoot = "Calibration.Joint.RightFoot".AsLocale("Right Foot");
    public static readonly LocaleText LeftKnee = "Calibration.Joint.LeftKnee".AsLocale("Left Knee");
    public static readonly LocaleText RightKnee = "Calibration.Joint.RightKnee".AsLocale("Right Knee");
    public static readonly LocaleText LeftElbow = "Calibration.Joint.LeftElbow".AsLocale("Left Elbow");
    public static readonly LocaleText RightElbow = "Calibration.Joint.RightElbow".AsLocale("Right Elbow");
    public static readonly LocaleText LeftShoulder = "Calibration.Joint.LeftShoulder".AsLocale("Left Shoulder");
    public static readonly LocaleText RightShoulder = "Calibration.Joint.RightShoulder".AsLocale("Right Shoulder");
    public static readonly LocaleText LeftWrist = "Calibration.Joint.LeftWrist".AsLocale("Left Wrist");
    public static readonly LocaleText RightWrist = "Calibration.Joint.RightWrist".AsLocale("Right Wrist");
}
