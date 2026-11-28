// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK5(Dictionary<string, string> aliases)
    {
        aliases["AvatarPoseBoxConstraint"] = "PoseBoxClamp";
        aliases["AvatarPoseRotationConstraint"] = "PoseRotationLimit";
        aliases["AvatarPoseOffset"] = "PoseOffset";
        // filter and priority keep their names, the part it sits under picks the socket
        aliases["AvatarPoseFilterInstaller"] = "WornPoseFilter";
        // named hand shape as a pose source, idle, fist and point keep their names
        aliases["FingerPosePreset"] = "HandPosePreset";
    }
}

public static partial class PackageMemberMapper
{
    // lands nowhere, our sockets have no simulated poses to tell apart, every tracked pose is clamped
    private const string IgnoredK5 = "\u0000k5";

    static partial void MemberAliasesK5(Dictionary<string, Dictionary<string, string>> table)
    {
        // anchor filter list = our seat's BodyPoses. entry node, required flag, filter list, filter reference and
        // priority keep their names on SeatBodyPose and PoseFilterEntry
        AliasK5(table, "Seat", "Filters", "BodyPoses");
        AliasK5(table, "PoseBoxClamp", "DefaultPoseReference", "FallbackPose");
        AliasK5(table, "PoseBoxClamp", "ProcessSimulatedPoses", IgnoredK5);
        AliasK5(table, "PoseRotationLimit", "TwistReferenceAxis", "TwistAxis");
        AliasK5(table, "HandPosePreset", "PresetPose", "Shape");
    }

    private static void AliasK5(Dictionary<string, Dictionary<string, string>> table, string ours, string stored, string mine)
    {
        if (!table.TryGetValue(ours, out var names))
            table[ours] = names = new Dictionary<string, string>(StringComparer.Ordinal);
        names[stored] = mine;
    }

    static partial void ApplyK5(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
    }
}
