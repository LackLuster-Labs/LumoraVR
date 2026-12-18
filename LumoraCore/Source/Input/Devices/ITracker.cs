// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public interface ITracker : ITrackedDevice
{
    // LOCAL ONLY, in practice a device serial
    // never replicate it, put it in a slot name or write it to a world
    string UniqueID { get; }

    // hash of the unique id salted with this machines secret, stable for this user, useless elsewhere
    // everything leaving the machine, slot names, replicated state, logs worth sharing, uses THIS -xlinka
    string PublicID { get; }

    TrackerRole SuggestedRole { get; }

    // 0..1, -1 when the runtime doesn't report it
    float BatteryLevel { get; }

    bool BatteryCharging { get; }

    // model like VIVE Tracker, empty = unknown. never a serial so its safe to show and save
    string Model => string.Empty;

    Worn.BatteryState Battery => Worn.BatteryState.Of(BatteryLevel, BatteryCharging);

    // user-set freeze, live pose ignored. used while calibrating and when a device spews garbage mid-session
    bool FreezeTracking { get; set; }
}

// tracker roles are persisted ordinals so append only and never renumber - xlinka
public enum TrackerRole
{
    None = 0,
    Waist = 1,
    Chest = 2,
    LeftFoot = 3,
    RightFoot = 4,
    LeftKnee = 5,
    RightKnee = 6,
    LeftElbow = 7,
    RightElbow = 8,
    LeftShoulder = 9,
    RightShoulder = 10,
    Camera = 11,
    Keyboard = 12,
    LeftWrist = 13,
    RightWrist = 14,
    LeftAnkle = 15,
    RightAnkle = 16,
}

public static class TrackerRoles
{
    // takes the segment after /user/vive_tracker_htcx/role/
    public static TrackerRole FromRolePath(string? rolePath)
    {
        if (string.IsNullOrEmpty(rolePath))
            return TrackerRole.None;

        int slash = rolePath.LastIndexOf('/');
        string tail = slash >= 0 ? rolePath[(slash + 1)..] : rolePath;

        return tail.ToLowerInvariant() switch
        {
            "waist" => TrackerRole.Waist,
            "chest" => TrackerRole.Chest,
            "left_foot" => TrackerRole.LeftFoot,
            "right_foot" => TrackerRole.RightFoot,
            "left_knee" => TrackerRole.LeftKnee,
            "right_knee" => TrackerRole.RightKnee,
            "left_elbow" => TrackerRole.LeftElbow,
            "right_elbow" => TrackerRole.RightElbow,
            "left_shoulder" => TrackerRole.LeftShoulder,
            "right_shoulder" => TrackerRole.RightShoulder,
            "camera" => TrackerRole.Camera,
            "keyboard" => TrackerRole.Keyboard,
            "left_wrist" => TrackerRole.LeftWrist,
            "right_wrist" => TrackerRole.RightWrist,
            "left_ankle" => TrackerRole.LeftAnkle,
            "right_ankle" => TrackerRole.RightAnkle,
            _ => TrackerRole.None,
        };
    }

    // camera and keyboard drive nothing, mapped onto a limb a spare puck drags an elbow around
    // an ankle puck is a foot puck. wrists name the hand and shoulders the clavicle only so the calibrator knows the
    // puck isnt for an elbow, the controllers own the hands and the solver turns the clavicles off the hands
    public static BodyNode ToBodyNode(TrackerRole role) => role switch
    {
        TrackerRole.Waist => BodyNode.Hips,
        TrackerRole.Chest => BodyNode.Chest,
        TrackerRole.LeftFoot => BodyNode.LeftFoot,
        TrackerRole.RightFoot => BodyNode.RightFoot,
        TrackerRole.LeftKnee => BodyNode.LeftLowerLeg,
        TrackerRole.RightKnee => BodyNode.RightLowerLeg,
        TrackerRole.LeftElbow => BodyNode.LeftLowerArm,
        TrackerRole.RightElbow => BodyNode.RightLowerArm,
        TrackerRole.LeftShoulder => BodyNode.LeftShoulder,
        TrackerRole.RightShoulder => BodyNode.RightShoulder,
        TrackerRole.LeftWrist => BodyNode.LeftHand,
        TrackerRole.RightWrist => BodyNode.RightHand,
        TrackerRole.LeftAnkle => BodyNode.LeftFoot,
        TrackerRole.RightAnkle => BodyNode.RightFoot,
        _ => BodyNode.NONE,
    };

    // only nodes the IK reads. the calibrator offers exactly these so a puck can't land on a joint that drives nothing
    // with the headset and both hands that is the eleven point body, a chest goes on the avatars chest bone, else its
    // upper chest, else its spine - xlinka
    public static readonly BodyNode[] Mappable =
    {
        BodyNode.Hips,
        BodyNode.Chest,
        BodyNode.LeftFoot,
        BodyNode.RightFoot,
        BodyNode.LeftLowerLeg,
        BodyNode.RightLowerLeg,
        BodyNode.LeftLowerArm,
        BodyNode.RightLowerArm,
    };

    public static bool IsMappable(BodyNode node)
    {
        for (int i = 0; i < Mappable.Length; i++)
        {
            if (Mappable[i] == node)
                return true;
        }
        return false;
    }
}
