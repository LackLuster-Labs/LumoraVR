// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK2(Dictionary<string, string> aliases)
    {
        // per-user values. the package override bag is our table of user entries, the gather is the same switch plus
        // a count of users with it on
        aliases["ValueUserOverride"] = "PerUserValue";
        aliases["ReferenceUserOverride"] = "PerUserReference";
        aliases["BooleanUserOverrideGather"] = "PerUserBoolTally";

        // which user, which node and the flip are set in ApplyFaceUser
        aliases["LookAtUser"] = "FaceUser";
        aliases["AutoLookAtUser"] = "FaceUser";
        aliases["LookAt"] = "FaceTarget";

        aliases["ValueSpatialVariableDriver"] = "ZoneValueDriver";
        aliases["NumericValueSpatialVariableDriver"] = "ZoneValueDriver";
        aliases["BoxConstantValueSpatialVariable"] = "BoxValueZone";
        aliases["SphereStartEndValueSpatialVariable"] = "SphereValueZone";

        aliases["AvatarAnchorTouchTrigger"] = "SeatTouchTrigger";
        aliases["MultiUserAvatarAnchor"] = "SeatSpawner";
        // plane only places a seat along a bench, read onto the spawner. pulls nothing, no magnet guide
        Carried.Add("SnapPlane");

        // stored clock offsets use a different epoch but differences between readings remain valid - xlinka
        aliases["AuthorityTimeBase"] = "TimeCounter";

        Carried.Add("LocaleStringDriver");
        Carried.Add("StaticLocaleProvider");
        // fixed UI colour palette, read through copies. every field it fed was saved holding its colour, a copy with
        // no source leaves its target alone
        Carried.Add("PlatformColorPalette");
        Carried.Add("License");
        Carried.Add("Comment");
        // unavailable account values retain their saved value - xlinka
        Carried.Add("CloudValueField");
        // worlds get no account details beyond what the session shows, left out on purpose
        Carried.Add("CloudUserInfo");
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, the Apply hook handles them
    // the generic pass runs after the hooks and would put the stored value straight back
    private const string HandledK2 = "\u0000k2";

    static partial void MemberAliasesK2(Dictionary<string, Dictionary<string, string>> table)
    {
        table["PerUserValue`1"] = new(StringComparer.Ordinal)
        {
            ["CreateOverrideOnWrite"] = HandledK2,
            ["ClearOnUserLeave"] = HandledK2,
            ["_overrides"] = "Overrides",
        };
        table["PerUserReference`1"] = new(StringComparer.Ordinal)
        {
            ["CreateOverrideOnWrite"] = HandledK2,
            ["ClearOnUserLeave"] = HandledK2,
            ["_overrides"] = "Overrides",
        };
        table["PerUserBoolTally"] = new(StringComparer.Ordinal)
        {
            ["ExcludeHeadless"] = "SkipServerHost",
        };
        table["FaceUser"] = new(StringComparer.Ordinal)
        {
            ["TargetUser"] = "User",
            ["TargetedUser"] = "User",
            ["_rotationDrive"] = "Rotation",
            ["_rotation"] = "Rotation",
            ["RotationOffset"] = HandledK2,
        };
        table["FaceTarget"] = new(StringComparer.Ordinal)
        {
            ["_target"] = "Rotation",
            ["TargetPointSpace"] = "TargetSpace",
            ["SwingReference"] = "SwingAxis",
            ["TwistReference"] = "TwistAxis",
            ["MaxSwing"] = "MaxSwingDegrees",
            ["MaxTwist"] = "MaxTwistDegrees",
            // the half turn goes on in ApplyK2, a stored offset landing after it by name took the turn back off
            ["RotationOffset"] = HandledK2,
        };
        table["PointSpace"] = new(StringComparer.Ordinal)
        {
            ["LocalSpace"] = "Origin",
            ["UseParentSpace"] = "UseParent",
            ["Default"] = "Fallback",
            ["OverrideRootSpace"] = "Override",
        };
        EnumValueAliases["Default"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["WorldRoot"] = "World",
            ["LocalUserSpace"] = "LocalUserParent",
            ["LocalUserRoot"] = "LocalUser",
        };
        table["SeatTouchTrigger"] = new(StringComparer.Ordinal)
        {
            ["Anchor"] = "TargetSeat",
            ["Enter"] = "AllowSit",
            ["Exit"] = "AllowRelease",
            ["AcceptPhysicalTouch"] = "AcceptFingertipTouch",
            ["Vibrate"] = "ContactHaptics",
        };
        table["TimeCounter"] = new(StringComparer.Ordinal)
        {
            ["BaseSpeed"] = "Speed",
            ["_actualSpeed"] = "_countedSpeed",
            ["_actualOffset"] = "Offset",
        };
        table["SeatSpawner"] = new(StringComparer.Ordinal)
        {
            ["AnchorsRoot"] = "SeatsRoot",
            ["AcceptPhysicalTouch"] = "AcceptFingertipTouch",
            ["AnchorPointSnap"] = HandledK2,
        };
        EnumValueAliases["Vibrate"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Short"] = "Light",
            ["Long"] = "Strong",
        };
        table["ZoneValueDriver`1"] = new(StringComparer.Ordinal)
        {
            ["Drive"] = "Target",
            ["VariableName"] = "ZoneName",
        };
        table["BoxValueZone`1"] = new(StringComparer.Ordinal)
        {
            ["VariableName"] = "ZoneName",
            ["BlendDistanceMode"] = "BlendMode",
        };
        table["SphereValueZone`1"] = new(StringComparer.Ordinal)
        {
            ["VariableName"] = "ZoneName",
            ["BlendDistanceMode"] = "BlendMode",
            ["Mode"] = "DistanceMode",
        };
    }

    static partial void ApplyK2(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        if (component is FaceUser face)
            ApplyFaceUser(face, data, remapUrl);
        else if (component is FaceTarget target)
        {
            // LookAt aims package +Z which is -Z after conversion and FaceTarget aims +Z itself, hence the half turn - xlinka
            floatQ offset = floatQ.Identity;
            if (StoredK2(data, "RotationOffset") is { } stored && TryConvert(stored, typeof(floatQ), out var converted, remapUrl, "RotationOffset")
                && converted is floatQ q)
                offset = q;
            target.RotationOffset.Value = floatQ.AxisAngleRad(float3.Up, MathF.PI) * offset;
            if (StoredK2(data, "SwingReference") == null)
                target.SwingAxis.Value = PackageHandedness.Point(float3.Forward);
            target.TwistAxis.Value = PackageHandedness.Point(float3.Right);
        }
        else if (component is PerUserValue<bool> boolOverride)
            ApplyPerUser(boolOverride.ClearOnUserLeave, boolOverride.Writes, data);
        else if (component.GetType() is { IsGenericType: true } type
            && (type.GetGenericTypeDefinition() == typeof(PerUserValue<>) || type.GetGenericTypeDefinition() == typeof(PerUserReference<>))
            && type.GetField(nameof(PerUserValue<int>.ClearOnUserLeave))?.GetValue(component) is Sync<bool> clear
            && type.GetField(nameof(PerUserValue<int>.Writes))?.GetValue(component) is Sync<PerUserWrite> writes)
            ApplyPerUser(clear, writes, data);
    }

    private static DataTreeNode? StoredK2(DataTreeDictionary data, string name)
        => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data");

    private static bool StoredBool(DataTreeDictionary data, string name, bool fallback)
        => StoredK2(data, name) is DataTreeValue { Value: bool value } ? value : fallback;

    // stored entries keep position and value, no user, saved users match no user here
    // position matters, userless entries stay for a drive or variable to fill at runtime, found by position -xlinka
    private static void ApplyPerUser(Sync<bool> clearOnUserLeave, Sync<PerUserWrite> writes, DataTreeDictionary data)
    {
        (clearOnUserLeave.Parent as IAuthoredDefault)?.KeepDefault();
        writes.Value = StoredBool(data, "CreateOverrideOnWrite", false) ? PerUserWrite.SetsOwn : PerUserWrite.SetsDefault;
        bool clear = StoredBool(data, "ClearOnUserLeave", false);
        bool persistent = StoredBool(data, "PersistentOverrides", true);
        clearOnUserLeave.Value = clear || !persistent;
    }

    private static void ApplyFaceUser(FaceUser face, DataTreeDictionary data, Func<Uri, Uri?> remapUrl)
    {
        floatQ offset = floatQ.Identity;
        if (StoredK2(data, "RotationOffset") is { } stored && TryConvert(stored, typeof(floatQ), out var converted, remapUrl, "RotationOffset")
            && converted is floatQ q)
            offset = q;

        var halfTurn = floatQ.AxisAngle(float3.Up, MathF.PI);
        bool auto = data.TryGetNode("AutoTarget") != null;
        if (auto)
        {
            face.Mode.Value = StoredBool(data, "AutoTarget", true) ? FacingUserMode.NearestUser : FacingUserMode.SpecificUser;
            face.FaceHead.Value = true;
            face.YawOnly.Value = false;
            face.RotationOffset.Value = offset;
            return;
        }

        face.Mode.Value = StoredBool(data, "TargetAtLocalUser", false) ? FacingUserMode.LocalUser : FacingUserMode.SpecificUser;
        face.FaceHead.Value = !(StoredK2(data, "PositionSource") is DataTreeValue { Value: string source }
            && string.Equals(source, "Root", StringComparison.OrdinalIgnoreCase));

        bool aroundAxis = StoredBool(data, "AroundAxis", false);
        float3 axis = float3.Up;
        if (StoredK2(data, "Axis") is { } axisNode && TryConvert(axisNode, typeof(float3), out var axisValue, remapUrl, "Axis")
            && axisValue is float3 a && a.LengthSquared > 1e-8f)
            axis = a.Normalized;
        face.YawOnly.Value = aroundAxis && axis.y > 0.999f;
        face.Up.Value = aroundAxis ? axis : float3.Up;
        face.RotationOffset.Value = StoredBool(data, "Invert", false) ? offset : halfTurn * offset;
    }
}

// resolve the bench plane after all slots exist and default to the bench slot - xlinka
internal static class WorldK2
{
    public static void FinishBenches(List<(Slot Slot, string Type, DataTreeDictionary Data)> parts)
    {
        if (parts.Count == 0)
            return;
        var planes = new Dictionary<string, (Slot Slot, DataTreeDictionary Data)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slot, type, data) in parts)
        {
            if (type == "SnapPlane" && (data.TryGetNode("ID") as DataTreeValue)?.Value is string { Length: > 0 } id)
                planes[id] = (slot, data);
        }
        foreach (var (slot, type, data) in parts)
        {
            if (type != "MultiUserAvatarAnchor" || slot.IsDestroyed || slot.GetComponent<Components.Avatar.SeatSpawner>() is not { } spawner)
                continue;
            if ((data.TryGetNode("AnchorPointSnap") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeValue { Value: string planeId }
                || PackageMemberMapper.IsNullId(planeId) || !planes.TryGetValue(planeId, out var plane) || plane.Slot.IsDestroyed)
                continue;
            spawner.PlaneSpace.Target = plane.Slot;
            // unstored normal = package plane faces forward
            var normal = PackageMemberMapper.ReadNumberArray(plane.Data, "Normal") is { Length: >= 3 } n
                ? new float3(n[0], n[1], n[2]) : float3.Forward;
            spawner.PlaneNormal.Value = PackageHandedness.Point(normal);
        }
    }
}
